using Megabonk.BonkWithFriends;
﻿using Il2CppInterop.Runtime.Attributes;
using Il2CppInterop.Runtime.Injection;


using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

using UnityEngine;

namespace Megabonk.BonkWithFriends.Debug;

[RegisterTypeInIl2Cpp]
public class DebugVisualizer : MonoBehaviour {
    public int lineCount = 100;
    public float radius = 3.0f;

    private static Material _lineMaterial;

    public DebugVisualizer(IntPtr intPtr) : base(intPtr) { }

    public DebugVisualizer() : base(ClassInjector.DerivedConstructorPointer<DebugVisualizer>()) => ClassInjector.DerivedConstructorBody(this);

    private static void CreateLineMaterial() {
        if (_lineMaterial != null) {
            return;
        }

        Shader shader = Shader.Find("Hidden/Internal-Colored");
        _lineMaterial = new Material(shader);
        _lineMaterial.hideFlags = HideFlags.HideAndDontSave;
        _lineMaterial.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
        _lineMaterial.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        _lineMaterial.SetInt("_Cull", (int)UnityEngine.Rendering.CullMode.Off);
        _lineMaterial.SetInt("_ZWrite", 0);
    }

    public void OnRenderObject() {
        CreateLineMaterial();
        _lineMaterial.SetPass(0);

        GL.PushMatrix();
        GL.MultMatrix(transform.localToWorldMatrix);

        GL.Begin(GL.LINES);
        for (int i = 0; i < lineCount; ++i) {
            float a = i / (float)lineCount;
            float angle = a * Mathf.PI * 2;
            GL.Color(new Color(a, 1 - a, 0, 0.8F));
            GL.Vertex3(0, 0, 0);
            GL.Vertex3(Mathf.Cos(angle) * radius, Mathf.Sin(angle) * radius, 0);
        }
        GL.End();
        GL.PopMatrix();
    }
}
