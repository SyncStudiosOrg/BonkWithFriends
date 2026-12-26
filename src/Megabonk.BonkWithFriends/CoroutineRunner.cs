using BepInEx.Unity.IL2CPP.Utils.Collections;
using Il2CppInterop.Runtime.Attributes;
using Il2CppInterop.Runtime.Injection;
using System;
using System.Collections;
using UnityEngine;

namespace Megabonk.BonkWithFriends;

[RegisterTypeInIl2Cpp]
internal sealed class CoroutineRunner : MonoBehaviour
{
    private static CoroutineRunner _instance;

    public CoroutineRunner(IntPtr ptr) : base(ptr) { }
    public CoroutineRunner() : base(ClassInjector.DerivedConstructorPointer<CoroutineRunner>())
        => ClassInjector.DerivedConstructorBody(this);

    internal static void Init(GameObject parent)
    {
        _instance = parent.AddComponent<CoroutineRunner>();
    }

    [HideFromIl2Cpp]
    internal static Coroutine Start(IEnumerator routine)
    {
        return _instance.StartCoroutine(routine.WrapToIl2Cpp());
    }

    [HideFromIl2Cpp]
    internal static void Stop(Coroutine coroutine)
    {
        if (coroutine != null)
            _instance.StopCoroutine(coroutine);
    }

    [HideFromIl2Cpp]
    internal static void Stop(object coroutine)
    {
        if (coroutine is Coroutine c)
            _instance.StopCoroutine(c);
    }
}
