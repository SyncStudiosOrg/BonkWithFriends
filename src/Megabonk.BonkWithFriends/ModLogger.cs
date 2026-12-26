using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;

using BepInEx.Logging;

using Il2CppInterop.Runtime;

using UnityEngine;

namespace Megabonk.BonkWithFriends;

internal static class ModLogger
{
    private static ManualLogSource _log;
    private static volatile bool _verboseEnabled;

    internal static bool IsVerboseEnabled => _verboseEnabled;

    // Shared limit, so a big fight doesn't flood the log. A slot is taken before the message is
    // built.
    private const int VerboseEntriesPerWindow = 100;
    private static readonly object VerboseLock = new();
    private static long _verboseWindowEnd;
    private static int _verboseEntries;
    private static long _verboseSuppressed;
    private static long _verboseNextSummary;

    internal static bool TryBeginVerbose()
    {
        if (!_verboseEnabled || _log == null) return false;
        long now = Environment.TickCount64;
        long suppressed = 0;
        bool allowed;
        lock (VerboseLock)
        {
            if (now >= _verboseWindowEnd)
            {
                _verboseWindowEnd = now + 1000;
                _verboseEntries = 0;
            }
            allowed = _verboseEntries < VerboseEntriesPerWindow;
            if (allowed) _verboseEntries++;
            else _verboseSuppressed++;

            if (_verboseSuppressed > 0 && now >= _verboseNextSummary)
            {
                suppressed = _verboseSuppressed;
                _verboseSuppressed = 0;
                _verboseNextSummary = now + RepeatIntervalMilliseconds;
            }
        }
        if (suppressed > 0)
            Diag($"[VerboseBudget] Skipped {suppressed} verbose entries since the previous summary; budget={VerboseEntriesPerWindow} entries per one-second window. Individual skipped details were not retained.");
        return allowed;
    }

    internal static void Init(ManualLogSource log)
    {
        _log = log;
#if DEBUG
        _verboseEnabled = true;
#else
        _verboseEnabled = Preferences.VerboseLogging?.Value == true;
#endif
    }

    // Keyed by where it was logged, not by text or id, so this can't grow forever.
    private const long RepeatIntervalMilliseconds = 5000;
    private static readonly object RepeatLock = new();
    private static readonly Dictionary<(string File, int Line, LogLevel Level), RepeatState> Repeats = new();
    private struct RepeatState
    {
        internal long NextTick;
        internal long Suppressed;
        internal string Member;
    }

    internal static void RefreshVerboseLogging()
    {
#if DEBUG
        _verboseEnabled = true;
#else
        _verboseEnabled = Preferences.VerboseLogging?.Value == true;
#endif
    }

    internal static void Msg(string message, [CallerFilePath] string file = "",
        [CallerMemberName] string member = "", [CallerLineNumber] int line = 0)
    {
        if (TryBeginVerbose()) Emit(LogLevel.Info, message, null, file, member, line);
    }

    // Arguments aren't even evaluated when logging is off or over the limit.
    internal static void Msg(ref VerboseLogInterpolatedStringHandler message,
        [CallerFilePath] string file = "", [CallerMemberName] string member = "",
        [CallerLineNumber] int line = 0)
    {
        if (message.Enabled) Emit(LogLevel.Info, message.GetText(), null, file, member, line);
    }

    internal static void Msg(object value, [CallerFilePath] string file = "",
        [CallerMemberName] string member = "", [CallerLineNumber] int line = 0)
    {
        if (TryBeginVerbose()) Emit(LogLevel.Info, value?.ToString(), null, file, member, line);
    }

    // Also shown in release builds. Repeats from the same line are grouped and counted.
    internal static void Warning(string message, [CallerFilePath] string file = "",
        [CallerMemberName] string member = "", [CallerLineNumber] int line = 0)
        => EmitLimited(LogLevel.Warning, message, null, file, member, line);

    internal static void Warning(string message, Exception ex, [CallerFilePath] string file = "",
        [CallerMemberName] string member = "", [CallerLineNumber] int line = 0)
        => EmitLimited(LogLevel.Warning, message, ex, file, member, line);

    internal static void Error(string message, [CallerFilePath] string file = "",
        [CallerMemberName] string member = "", [CallerLineNumber] int line = 0)
        => EmitLimited(LogLevel.Error, message, null, file, member, line);

    internal static void Error(Exception ex, [CallerFilePath] string file = "",
        [CallerMemberName] string member = "", [CallerLineNumber] int line = 0)
        => EmitLimited(LogLevel.Error, "Operation failed with an exception.", ex, file, member, line);

    internal static void Error(string message, Exception ex, [CallerFilePath] string file = "",
        [CallerMemberName] string member = "", [CallerLineNumber] int line = 0)
        => EmitLimited(LogLevel.Error, message, ex, file, member, line);

    // For rare events we need when looking into release builds.
    internal static void Diag(string message, [CallerFilePath] string file = "",
        [CallerMemberName] string member = "", [CallerLineNumber] int line = 0)
        => Emit(LogLevel.Info, message, null, file, member, line);

    private static void EmitLimited(LogLevel level, string message, Exception ex,
        string file, string member, int line)
    {
        if (_log == null) return;
        long suppressed = 0;
        long now = Environment.TickCount64;
        var key = (file, line, level);
        lock (RepeatLock)
        {
            if (Repeats.TryGetValue(key, out var state))
            {
                if (now < state.NextTick)
                {
                    state.Suppressed++;
                    Repeats[key] = state;
                    return;
                }
                suppressed = state.Suppressed;
            }
            Repeats[key] = new RepeatState { NextTick = now + RepeatIntervalMilliseconds, Member = member };
        }
        if (suppressed > 0)
            message += $" Additional events suppressed at this source since its previous report: {suppressed}.";
        Emit(level, message, ex, file, member, line);
    }

    // Writes the remaining counts, in case the error stops before the next report.
    internal static void FlushSuppressed()
    {
        long verboseSuppressed;
        lock (VerboseLock)
        {
            verboseSuppressed = _verboseSuppressed;
            _verboseSuppressed = 0;
            _verboseWindowEnd = 0;
            _verboseEntries = 0;
            _verboseNextSummary = 0;
        }
        if (verboseSuppressed > 0)
            Diag($"[VerboseBudget] Additional verbose entries skipped before cleanup: {verboseSuppressed}.");
        List<(string File, int Line, LogLevel Level, RepeatState State)> pending = new();
        lock (RepeatLock)
        {
            foreach (var entry in Repeats)
                if (entry.Value.Suppressed > 0)
                    pending.Add((entry.Key.File, entry.Key.Line, entry.Key.Level, entry.Value));
            Repeats.Clear();
        }
        foreach (var item in pending)
            Emit(item.Level, $"Additional events suppressed at this source before cleanup: {item.State.Suppressed}.",
                null, item.File, item.State.Member, item.Line);
    }

    private static void Emit(LogLevel level, string message, Exception ex, string file, string member, int line)
    {
        var origin = Path.GetFileNameWithoutExtension(file);
        var text = $"[{origin}.{member}:{line}] {message}";
        if (ex != null) text += $"\n{ex}";
        _log?.Log(level, text);
    }

    // Copies Unity errors, exceptions and asserts to the BepInEx log. Otherwise we never see the
    // game's own null checks fail.
    internal static void HookUnityLogs()
    {
        try
        {
            var callback = DelegateSupport.ConvertDelegate<Application.LogCallback>(
                new Action<string, string, LogType>(OnUnityLogMessage));
            Application.add_logMessageReceived(callback);
        }
        catch (Exception ex)
        {
            Error("[ModLogger] Failed to hook Unity logs — enable [Logging] UnityLogListening in BepInEx.cfg instead", ex);
        }
    }

    private static void OnUnityLogMessage(string condition, string stackTrace, LogType type)
    {
        try
        {
            if (type != LogType.Exception && type != LogType.Error && type != LogType.Assert)
                return;

            Error($"[UnityLog:{type}] {condition}\n{stackTrace}");
        }
        catch
        {
            // Don't throw back into Unity's logger.
        }
    }
}

// Makes ModLogger.Msg($"...") only build the string when it's logged.
[InterpolatedStringHandler]
internal ref struct VerboseLogInterpolatedStringHandler
{
    private DefaultInterpolatedStringHandler _builder;
    internal bool Enabled { get; }
    public VerboseLogInterpolatedStringHandler(int literalLength, int formattedCount, out bool shouldAppend)
    {
        shouldAppend = ModLogger.TryBeginVerbose();
        Enabled = shouldAppend;
        _builder = shouldAppend ? new DefaultInterpolatedStringHandler(literalLength, formattedCount) : default;
    }
    public void AppendLiteral(string value) => _builder.AppendLiteral(value);
    public void AppendFormatted<T>(T value) => _builder.AppendFormatted(value);
    public void AppendFormatted<T>(T value, string format) => _builder.AppendFormatted(value, format);
    public void AppendFormatted<T>(T value, int alignment) => _builder.AppendFormatted(value, alignment);
    public void AppendFormatted<T>(T value, int alignment, string format) => _builder.AppendFormatted(value, alignment, format);
    internal string GetText() => _builder.ToStringAndClear();
}
