using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Renders small preview pictures of parts and connections at runtime so the catalog can show what they look like.
/// Each preview is drawn once from a temporary copy of the meshes placed far from the scene and then cached.
/// </summary>
public static class CatalogThumbnails
{
    private const int Size = 192;
    private const float FieldOfView = 30f;
    private static readonly Vector3 StagingOrigin = new Vector3(0f, -10000f, 0f);
    private static readonly Vector3 ViewDirection = new Vector3(1f, 0.6f, -1f).normalized;
    private static readonly Dictionary<string, Texture> Cache = new Dictionary<string, Texture>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetSession() => Cache.Clear();

    /// <summary>The meshes that make up a part: its own, or those of the object that carries the outline.</summary>
    public static List<MeshRenderer> RenderersOf(XRInspectablePart part)
    {
        var renderers = new List<MeshRenderer>();
        Collect(part.transform, renderers);
        if (renderers.Count == 0 && part.transform.parent != null)
        {
            Collect(part.transform.parent, renderers);
        }
        return renderers;
    }

    public static List<MeshRenderer> RenderersOf(IEnumerable<XRInspectablePart> parts)
    {
        var renderers = new List<MeshRenderer>();
        foreach (XRInspectablePart part in parts)
        {
            renderers.AddRange(RenderersOf(part));
        }
        return renderers;
    }

    public static Texture Get(string key, List<MeshRenderer> renderers)
    {
        if (Cache.TryGetValue(key, out Texture cached) && cached != null)
        {
            return cached;
        }

        Texture texture = Render(renderers);
        Cache[key] = texture;
        return texture;
    }

    private static void Collect(Transform root, List<MeshRenderer> into)
    {
        foreach (MeshRenderer renderer in root.GetComponentsInChildren<MeshRenderer>(true))
        {
            if (renderer.gameObject.name != "__OutlineOverlay" && renderer.GetComponent<MeshFilter>() != null
                && renderer.GetComponent<MeshFilter>().sharedMesh != null && !into.Contains(renderer))
            {
                into.Add(renderer);
            }
        }
    }

    private static Texture Render(List<MeshRenderer> renderers)
    {
        if (renderers.Count == 0)
        {
            return null;
        }

        Bounds bounds = renderers[0].bounds;
        foreach (MeshRenderer renderer in renderers)
        {
            bounds.Encapsulate(renderer.bounds);
        }

        var stage = new GameObject("CatalogThumbnailStage");
        stage.transform.position = StagingOrigin;
        foreach (MeshRenderer source in renderers)
        {
            var copy = new GameObject("Copy", typeof(MeshFilter), typeof(MeshRenderer));
            copy.transform.SetParent(stage.transform, false);
            copy.transform.SetPositionAndRotation(StagingOrigin + (source.transform.position - bounds.center),
                source.transform.rotation);
            copy.transform.localScale = source.transform.lossyScale;
            copy.GetComponent<MeshFilter>().sharedMesh = source.GetComponent<MeshFilter>().sharedMesh;
            copy.GetComponent<MeshRenderer>().sharedMaterials = source.sharedMaterials;
        }

        var cameraObject = new GameObject("CatalogThumbnailCamera", typeof(Camera));
        Camera camera = cameraObject.GetComponent<Camera>();
        camera.enabled = false;
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(0.16f, 0.16f, 0.18f, 1f);
        camera.fieldOfView = FieldOfView;
        float distance = bounds.extents.magnitude / Mathf.Sin(FieldOfView * 0.5f * Mathf.Deg2Rad) * 1.1f;
        camera.nearClipPlane = Mathf.Max(0.01f, distance - bounds.extents.magnitude * 1.5f);
        camera.farClipPlane = distance + bounds.extents.magnitude * 1.5f;
        cameraObject.transform.position = StagingOrigin + ViewDirection * distance;
        cameraObject.transform.LookAt(StagingOrigin);

        var texture = new RenderTexture(Size, Size, 24, RenderTextureFormat.ARGB32);
        camera.targetTexture = texture;
        camera.Render();

        camera.targetTexture = null;
        Object.Destroy(cameraObject);
        Object.Destroy(stage);
        return texture;
    }
}
