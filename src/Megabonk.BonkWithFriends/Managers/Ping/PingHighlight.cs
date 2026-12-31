using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace Megabonk.BonkWithFriends.Managers.Ping;

// Outline around a pinged enemy or object, also visible through walls. Uses the game's outline
// materials but not its Outline component, which the game adds and removes itself when you look at
// an object.
internal sealed class PingHighlight
{
    private const float Width = 6f;
    private const int MaxRenderers = 16;
    private const float ZTestAlways = 8f;

    private static Material _maskSource;
    private static Material _fillSource;

    private readonly List<Renderer> _renderers = new();
    private Material _mask;
    private Material _fill;

    private PingHighlight() { }

    internal static PingHighlight ForEnemy(Renderer renderer, Color color)
    {
        var highlight = Create(color);
        highlight?.Add(renderer);
        return highlight;
    }

    internal static PingHighlight ForObject(GameObject target, Color color)
    {
        var highlight = Create(color);
        if (highlight == null)
            return null;

        foreach (var renderer in target.GetComponentsInChildren<MeshRenderer>())
            highlight.Add(renderer);
        foreach (var renderer in target.GetComponentsInChildren<SkinnedMeshRenderer>())
            highlight.Add(renderer);
        return highlight;
    }

    internal void Remove()
    {
        foreach (var renderer in _renderers)
        {
            if (renderer)
                RemoveFrom(renderer);
        }
        _renderers.Clear();

        Object.Destroy(_mask);
        Object.Destroy(_fill);
    }

    private static PingHighlight Create(Color color)
    {
        if (!_maskSource)
            _maskSource = UnityEngine.Resources.Load<Material>("Materials/OutlineMask");
        if (!_fillSource)
            _fillSource = UnityEngine.Resources.Load<Material>("Materials/OutlineFill");
        if (!_maskSource || !_fillSource)
        {
            ModLogger.Warning("[TeamPing] The game's outline materials are missing; pings have no outline.");
            return null;
        }

        var highlight = new PingHighlight
        {
            _mask = Object.Instantiate(_maskSource),
            _fill = Object.Instantiate(_fillSource)
        };
        highlight._mask.SetFloat("_ZTest", ZTestAlways);
        highlight._fill.SetFloat("_ZTest", ZTestAlways);
        highlight._fill.SetColor("_OutlineColor", color);
        highlight._fill.SetFloat("_OutlineWidth", Width);
        return highlight;
    }

    private void Add(Renderer renderer)
    {
        if (!renderer || !renderer.enabled || _renderers.Count >= MaxRenderers)
            return;

        var current = renderer.sharedMaterials;
        var materials = new Il2CppReferenceArray<Material>(current.Length + 2);
        for (int i = 0; i < current.Length; i++)
            materials[i] = current[i];
        materials[current.Length] = _mask;
        materials[current.Length + 1] = _fill;
        renderer.sharedMaterials = materials;
        _renderers.Add(renderer);
    }

    // Only take out ours, the game may have changed the others meanwhile.
    private void RemoveFrom(Renderer renderer)
    {
        var current = renderer.sharedMaterials;
        int kept = 0;
        for (int i = 0; i < current.Length; i++)
        {
            if (!IsOurs(current[i]))
                kept++;
        }
        if (kept == current.Length)
            return;

        var materials = new Il2CppReferenceArray<Material>(kept);
        int next = 0;
        for (int i = 0; i < current.Length; i++)
        {
            if (!IsOurs(current[i]))
                materials[next++] = current[i];
        }
        renderer.sharedMaterials = materials;
    }

    private bool IsOurs(Material material) =>
        material is not null && (material.Pointer == _mask.Pointer || material.Pointer == _fill.Pointer);
}
