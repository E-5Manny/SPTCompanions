using System;
using System.Linq;
using EFT;
using UnityEngine;

namespace SPTCompanions.Client.World;

/// <summary>
/// What her head is drawn with, in the log. Her own head brings shaders made for the game before SPT 5.0: one this game
/// can't run shows up pink or not at all, and this says which.
/// </summary>
internal static class HeadCheck
{
    internal static void Log(string tag, PlayerBody body)
    {
        try
        {
            if (body == null || body.BodySkins == null || !body.BodySkins.ContainsKey(EBodyModelPart.Head))
            {
                CompanionsPlugin.Log.LogWarning($"{tag}: she has no head on her model.");
                return;
            }

            var head = body.BodySkins[EBodyModelPart.Head];
            var renderers = head.GetComponentsInChildren<Renderer>(true);
            CompanionsPlugin.Log.LogInfo($"{tag}: her head is {head.name}, {renderers.Length} part(s) drawn.");
            foreach (var renderer in renderers)
            {
                var mesh = renderer.TryCast<SkinnedMeshRenderer>()?.sharedMesh;
                var bad = 0;
                var said = renderer.sharedMaterials.Select(material =>
                {
                    var shader = material == null ? null : material.shader;
                    var ok = shader != null && shader.isSupported && shader.name != "Hidden/InternalErrorShader";
                    bad += ok ? 0 : 1;
                    return material == null ? "NO MATERIAL" : $"{material.name}: {(shader == null ? "NO SHADER" : shader.name)}{(ok ? "" : " NOT SUPPORTED")}";
                }).ToList();
                var line = $"{tag}: {renderer.name}{(renderer.enabled ? "" : " (off)")}, {(mesh == null ? "NO MESH" : $"{mesh.vertexCount} points in {mesh.subMeshCount} part(s)")}; {string.Join("; ", said)}.";
                if (bad > 0 || mesh == null)
                {
                    CompanionsPlugin.Log.LogWarning(line);
                }
                else
                {
                    CompanionsPlugin.Log.LogInfo(line);
                }
            }
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"{tag}: couldn't read what her head is drawn with: {ex.Message}");
        }
    }
}
