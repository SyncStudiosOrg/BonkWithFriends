using Megabonk.BonkWithFriends.Networking.Steam;


using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Tasks;

namespace Megabonk.BonkWithFriends.Networking.Messages;

internal sealed class NetworkMessageDispatcher {
    private const int DefaultNetworkMessageCacheSize = 32;
    private const int DefaultHandlerSize = 16;

    private Dictionary<Type, NetworkMessageAttribute> _networkMessageCache;
    private Dictionary<MessageType, MessageSendFlags> _sendFlagsCache;

    private Dictionary<MessageType, SteamNetworkMessageDelegate> _handlers;

    private bool _isServer;

    internal bool IsSetup { get; private set; }

    internal NetworkMessageDispatcher(bool isServer) {
        _isServer = isServer;

        _networkMessageCache = new Dictionary<Type, NetworkMessageAttribute>(DefaultNetworkMessageCacheSize);
        _sendFlagsCache = new Dictionary<MessageType, MessageSendFlags>(DefaultNetworkMessageCacheSize);

        _handlers = new Dictionary<MessageType, SteamNetworkMessageDelegate>(DefaultHandlerSize);

        Setup();
    }

    private void Setup() {
        var currentAssembly = Assembly.GetExecutingAssembly();
        var allTypesInCurrentAssembly = currentAssembly.GetTypes();

        foreach (var type in allTypesInCurrentAssembly) {
            if (type == null)
                continue;

            if (!type.IsSubclassOf(typeof(MessageBase)))
                continue;

            var networkMessageAttribute = type.GetCustomAttribute<NetworkMessageAttribute>();
            if (networkMessageAttribute == null)
                continue;

            _networkMessageCache[type] = networkMessageAttribute;
            _sendFlagsCache[networkMessageAttribute.Type] = networkMessageAttribute.SendFlags;
        }

        foreach (var type in allTypesInCurrentAssembly) {
            if (type == null)
                continue;


            var allStaticMethodsInType = type.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            var allInstanceMethodsInType = type.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

            MemberInfo fieldOrPropertyInfo = null;
            var fieldInfo = type.GetField("Instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.IgnoreCase);
            var propertyInfo = type.GetProperty("Instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.IgnoreCase);
            if (fieldInfo != null)
                fieldOrPropertyInfo = fieldInfo;
            else if (propertyInfo != null)
                fieldOrPropertyInfo = propertyInfo;

            foreach (var staticMethod in allStaticMethodsInType) {
                if (staticMethod == null)
                    continue;

                var networkMessageHandlerAttribute = staticMethod.GetCustomAttribute<NetworkMessageHandlerAttribute>();
                if (networkMessageHandlerAttribute == null || networkMessageHandlerAttribute.Type == MessageType.None)
                    continue;


                var returnParamterInfo = staticMethod.ReturnParameter;
                if (returnParamterInfo == null || returnParamterInfo.ParameterType != typeof(void))
                    continue;

                var parameters = staticMethod.GetParameters();
                if (parameters == null || parameters.Length != 1)
                    continue;

                var steamNetworkMessageParameter = parameters[0];
                if (steamNetworkMessageParameter == null || steamNetworkMessageParameter.ParameterType != typeof(SteamNetworkMessage))
                    continue;

                var messageType = networkMessageHandlerAttribute.Type;

                var parameterExpression = Expression.Parameter(typeof(SteamNetworkMessage), nameof(SteamNetworkMessage).ToLower());
                var methodCallExpression = Expression.Call(staticMethod, parameterExpression);
                var lambdaExpression = Expression.Lambda<Action<SteamNetworkMessage>>(methodCallExpression, parameterExpression);
                var steamNetworkMessageAction = lambdaExpression.Compile();

                var snmd = new SteamNetworkMessageDelegate(steamNetworkMessageAction);


                if (messageType != MessageType.None)
                    _handlers[messageType] = snmd;

            }


            foreach (var instanceMethod in allInstanceMethodsInType) {
                if (instanceMethod == null)
                    continue;

                var networkMessageHandlerAttribute = instanceMethod.GetCustomAttribute<NetworkMessageHandlerAttribute>();
                if (networkMessageHandlerAttribute == null || networkMessageHandlerAttribute.Type == MessageType.None)
                    continue;


                if (fieldOrPropertyInfo == null)
                    throw new NullReferenceException($"{nameof(fieldOrPropertyInfo)} for: {type.FullName}");

                var returnParamterInfo = instanceMethod.ReturnParameter;
                if (returnParamterInfo == null || returnParamterInfo.ParameterType != typeof(void))
                    continue;

                var parameters = instanceMethod.GetParameters();
                if (parameters == null || parameters.Length != 1)
                    continue;

                var steamNetworkMessageParameter = parameters[0];
                if (steamNetworkMessageParameter == null || steamNetworkMessageParameter.ParameterType != typeof(SteamNetworkMessage))
                    continue;

                var messageType = networkMessageHandlerAttribute.Type;

                var parameterExpression = Expression.Parameter(typeof(SteamNetworkMessage), nameof(SteamNetworkMessage).ToLower());

                var fieldOrPropertyInfoType = fieldOrPropertyInfo.GetType();
                var fieldOrPropertyInfoTypeBaseType = fieldOrPropertyInfoType.BaseType;
                var fieldOrPropertyInfoTypeBaseTypeBaseType = fieldOrPropertyInfoTypeBaseType.BaseType;

                MemberExpression memberExpression = null;
                if (fieldOrPropertyInfoTypeBaseTypeBaseType == typeof(FieldInfo)) {
                    var instanceFieldInfo = fieldOrPropertyInfo as FieldInfo;

                    var instanceMemberExpression = Expression.Field(null, instanceFieldInfo);
                    memberExpression = instanceMemberExpression;
                } else if (fieldOrPropertyInfoTypeBaseType == typeof(PropertyInfo)) {
                    var instancePropertyInfo = fieldOrPropertyInfo as PropertyInfo;

                    var instanceMemberExpression = Expression.Property(null, instancePropertyInfo);
                    memberExpression = instanceMemberExpression;
                }

                if (memberExpression == null)
                    continue;

                var instanceType = memberExpression.Type;
                var methodCallExpression = Expression.Call(memberExpression, instanceMethod, parameterExpression);

                var nullCheckExpression = Expression.NotEqual(memberExpression, Expression.Constant(null, instanceType));

                var ifThenExpression = Expression.IfThen(nullCheckExpression, methodCallExpression);

                var lambdaExpression = Expression.Lambda<Action<SteamNetworkMessage>>(ifThenExpression, parameterExpression);
                var steamNetworkMessageAction = lambdaExpression.Compile();



                var steamNetworkMessageDelegate = new SteamNetworkMessageDelegate(steamNetworkMessageAction);


                if (messageType != MessageType.None) {
                    if (_handlers.TryGetValue(messageType, out var snmd)) {
                        _handlers[messageType] = (SteamNetworkMessageDelegate)SteamNetworkMessageDelegate.Combine(snmd, steamNetworkMessageDelegate);
                    } else {
                        _handlers[messageType] = steamNetworkMessageDelegate;
                    }
                }

            }
        }

        IsSetup = true;
        ModLogger.Diag($"[NetworkDispatch] Ready: role={(_isServer ? "host" : "client")}, messageTypes={_networkMessageCache.Count}, handledTypes={_handlers.Count}.");
    }

    internal SteamNetworkMessageDelegate GetHandler(MessageType messageType) {
        if (_handlers is { Count: > 0 } && messageType != MessageType.None) {
            if (_handlers.TryGetValue(messageType, out var snmd)) {
                return snmd;
            }
        }

        return null;
    }

    internal SteamNetworkMessageDelegate GetHandler(Type type) {
        if (!_networkMessageCache.TryGetValue(type, out var nma))
            return null;

        var messageType = nma.Type;
        if (messageType == MessageType.None)
            return null;

        if (_handlers is { Count: > 0 } && messageType != MessageType.None) {
            if (_handlers.TryGetValue(messageType, out var snmd)) {
                return snmd;
            }
        }

        return null;
    }

    internal (MessageType messageType, MessageSendFlags messageSendFlags) GetMessageTypeAndSendFlags(Type type) {
        if (!_networkMessageCache.TryGetValue(type, out var nma))
            return default;

        var messageType = nma.Type;
        if (messageType == MessageType.None)
            return default;

        return (nma.Type, nma.SendFlags);
    }

    internal MessageSendFlags GetMessageSendFlags(MessageType messageType) {
        if (messageType == MessageType.None)
            throw new ArgumentOutOfRangeException(nameof(messageType));

        if (!_sendFlagsCache.TryGetValue(messageType, out var msf))
            throw new KeyNotFoundException(nameof(messageType));

        return msf;
    }

    internal void Dispatch(SteamNetworkMessage steamNetworkMessage) {
        if (!IsSetup || steamNetworkMessage == null)
            return;

        var messageType = steamNetworkMessage.Type;

        // The server only handles client messages, and a client only server messages.
        if ((_isServer && messageType > MessageType.ServerBase && messageType < MessageType.ClientBase)
           || (!_isServer && messageType > MessageType.ClientBase && messageType < MessageType.SharedBase))
        {
            ModLogger.Warning($"[NetworkDispatch] Dropped message for the wrong receiver role; type={messageType}, sender={steamNetworkMessage.SteamUserId}, role={(_isServer ? "host" : "client")}.");
            return;
        }

        var handler = GetHandler(messageType);
        if (handler == null)
        {
            ModLogger.Warning($"[NetworkDispatch] Dropped message without a registered handler; type={messageType} ({(ushort)messageType}), sender={steamNetworkMessage.SteamUserId}, role={(_isServer ? "host" : "client")}.");
            return;
        }

        try {
            handler(steamNetworkMessage);
        } catch (Exception e) {
            ModLogger.Error($"[NetworkDispatch] Handler failed; message={messageType}, sender={steamNetworkMessage.SteamUserId}, connection={steamNetworkMessage.SteamNetConnectionHandle}, role={(_isServer ? "host" : "client")}. Remaining processing for this message was aborted.", e);
        }
    }

    internal void Reset() {
        _networkMessageCache?.Clear();
        _sendFlagsCache?.Clear();

        _handlers?.Clear();
    }
}

internal delegate void SteamNetworkMessageDelegate(SteamNetworkMessage steamNetworkMessage);

internal delegate void SteamNetworkMessageInstanceDelegate<T>(T instance, SteamNetworkMessage steamNetworkMessage);
