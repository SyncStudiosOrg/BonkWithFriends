using Megabonk.BonkWithFriends;
﻿using Il2CppInterop.Runtime.Attributes;
using Il2CppInterop.Runtime.Injection;


using System;

using UnityEngine;

namespace Megabonk.BonkWithFriends.UI
{
    [RegisterTypeInIl2Cpp]
    public class Billboard : MonoBehaviour
    {
        private Transform _cameraTransform;

        public Billboard(IntPtr intPtr) : base(intPtr) { }

        public Billboard() : base(ClassInjector.DerivedConstructorPointer<Billboard>()) => ClassInjector.DerivedConstructorBody(this);

        private void Start()
        {
            if (Camera.main != null)
            {
                _cameraTransform = Camera.main.transform;
            }
        }

        private void LateUpdate()
        {
            if (_cameraTransform is not null)
            {
                // Only turn around the Y axis, so it doesn't tilt.
                transform.LookAt(transform.position + _cameraTransform.rotation * Vector3.forward,
                    _cameraTransform.rotation * Vector3.up);
            }
        }
    }
}