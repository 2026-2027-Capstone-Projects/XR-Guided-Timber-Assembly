using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Localization;
using UnityEngine.UI;

/// <summary>
/// Hold the dominant hand's upper button to open a radial menu in front of the headset, move that controller
/// toward an option, and release to run it. Releasing without moving cancels.
/// Add commands by appending to <see cref="Commands"/> (and an <see cref="Icon"/> stroke set if it needs a new
/// icon); only commands whose availability check passes are shown.
/// </summary>
public class RadialMenu : MonoBehaviour
{
    private const string TableName = "InspectionMessages";
    private const float CanvasScale = 0.002f;
    private const float OuterRadius = 150f;
    private const float InnerRadius = 75f;
    private const float IconSize = 64f;
    private const float SegmentGapDegrees = 4f;

    private enum Icon { Reset, Resize, Explode, Close, StructureMode, ConnectionMode, PartMode, OpenCatalog, CloseCatalog }

    private sealed class Command
    {
        public readonly LocalizedString Label;
        public readonly Icon Icon;
        public readonly Func<bool> IsAvailable;
        public readonly Action Run;

        public Command(string key, Icon icon, Func<bool> isAvailable, Action run)
        {
            Label = new LocalizedString(TableName, key);
            Icon = icon;
            IsAvailable = isAvailable;
            Run = run;
        }
    }

    private static readonly Command[] Commands =
    {
        new Command("RadialResetView", Icon.Reset, () => InspectionViewController.Active != null,
            () => InspectionViewController.Active.ResetInspectionView()),
        new Command("RadialToggleSize", Icon.Resize, () => InspectionViewController.Active != null,
            () => InspectionViewController.Active.ToggleEnlargement()),
        new Command("RadialToggleExplode", Icon.Explode,
            () => PopupUIManager.Instance != null && PopupUIManager.Instance.HasActiveConnection,
            () => PopupUIManager.Instance.ToggleConnectionExplosion()),
        new Command("RadialClosePanel", Icon.Close,
            () => PopupUIManager.Instance != null && !PopupUIManager.Instance.IsIdle,
            () => PopupUIManager.Instance.ClosePopup()),
        new Command("RadialStructureMode", Icon.StructureMode, () => IsNotIn(InteractionMode.Structure),
            () => GoTo(InteractionMode.Structure)),
        new Command("RadialConnectionMode", Icon.ConnectionMode, () => IsNotIn(InteractionMode.Connection),
            () => GoTo(InteractionMode.Connection)),
        new Command("RadialSingleMode", Icon.PartMode, () => IsNotIn(InteractionMode.Part),
            () => GoTo(InteractionMode.Part)),
        new Command("RadialOpenCatalog", Icon.OpenCatalog,
            () => InteractionModeState.Current == InteractionMode.Structure && !PartCatalogPanel.Exists,
            PartCatalogPanel.Open),
        new Command("RadialCloseCatalog", Icon.CloseCatalog,
            () => InteractionModeState.Current == InteractionMode.Structure && PartCatalogPanel.Exists,
            PartCatalogPanel.Close),
    };

    private static bool IsNotIn(InteractionMode mode) =>
        PopupUIManager.Instance != null && InteractionModeState.Current != mode;

    private static string ModeKey(InteractionMode mode)
    {
        switch (mode)
        {
            case InteractionMode.Connection: return "RadialConnectionMode";
            case InteractionMode.Part: return "RadialSingleMode";
            default: return "RadialStructureMode";
        }
    }

    // Jumps straight to a layer, unwinding whatever is open: a part opened from a connection falls back to that
    // connection, while going to Part keeps an open connection so its parts can be picked.
    private static void GoTo(InteractionMode mode)
    {
        PopupUIManager popup = PopupUIManager.Instance;
        if (popup == null)
        {
            return;
        }

        if (mode == InteractionMode.Structure)
        {
            popup.CloseAll();
        }
        else if (mode == InteractionMode.Connection && popup.HasActiveInspection)
        {
            if (popup.HasConnectionContext)
            {
                popup.ClosePopup();
            }
            else
            {
                popup.CloseAll();
            }
        }

        if (InteractionModeState.Current != mode)
        {
            InteractionModeState.Set(mode);
            CameraNotification.ShowOnMainCamera(new LocalizedString(TableName, ModeKey(mode)));
        }
    }

    [SerializeField, Min(0.1f)] private float distanceFromHead = 0.8f;
    [SerializeField, Min(0.005f)] private float selectionDeadZone = 0.04f;
    [SerializeField] private Color normalColor = new Color(0.9f, 0.35f, 0.25f, 0.9f);
    [SerializeField] private Color highlightColor = new Color(1f, 0.05f, 0.05f, 1f);

    private readonly List<Command> openCommands = new List<Command>();
    private readonly List<Image> segments = new List<Image>();
    private readonly List<Image> icons = new List<Image>();
    private readonly Dictionary<Icon, Sprite> iconSprites = new Dictionary<Icon, Sprite>();
    private Sprite ringSprite;
    private TMP_Text centerLabel;
    private Transform menuRoot;
    private Vector3 originPosition;
    private bool isOpen;
    private int selectedIndex = -1;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Create()
    {
        if (FindFirstObjectByType<RadialMenu>() == null)
        {
            DontDestroyOnLoad(new GameObject("RadialMenu", typeof(RadialMenu)));
        }
    }

    private void Update()
    {
        // Desktop/editor shortcut: cycle Structure -> Connection -> Part
        if (Keyboard.current != null && Keyboard.current.mKey.wasPressedThisFrame)
        {
            GoTo((InteractionMode)(((int)InteractionModeState.Current + 1) % 3));
        }

        if (!QuestInspectionInput.IsAvailable || !QuestInspectionInput.HasHandedness)
        {
            Close(false);
            return;
        }

        InputAction menu = QuestInspectionInput.Menu;
        if (!isOpen)
        {
            if (menu.WasPressedThisFrame())
            {
                Open();
            }
        }
        else if (menu.IsPressed() && QuestInspectionInput.Tracked.IsPressed())
        {
            UpdateSelection();
        }
        else
        {
            Close(true);
        }
    }

    private void OnDisable()
    {
        Close(false);
    }

    private void Open()
    {
        Camera cam = Camera.main;
        if (cam == null)
        {
            return;
        }

        openCommands.Clear();
        foreach (Command command in Commands)
        {
            if (command.IsAvailable())
            {
                openCommands.Add(command);
            }
        }
        if (openCommands.Count == 0)
        {
            return;
        }

        BuildMenu();
        Vector3 center = cam.transform.position + cam.transform.forward * distanceFromHead;
        menuRoot.SetPositionAndRotation(center, Quaternion.LookRotation(center - cam.transform.position));
        LayoutSegments();

        originPosition = QuestInspectionInput.Position.ReadValue<Vector3>();
        selectedIndex = -1;
        ApplyHighlight();
        menuRoot.gameObject.SetActive(true);
        isOpen = true;
    }

    // Segment i covers the arc centered on i * sector degrees clockwise from the top.
    private void LayoutSegments()
    {
        float sector = 360f / openCommands.Count;
        float gap = openCommands.Count > 1 ? SegmentGapDegrees : 0f;
        float iconRadius = (OuterRadius + InnerRadius) / 2f;
        for (int i = 0; i < segments.Count; i++)
        {
            bool used = i < openCommands.Count;
            segments[i].gameObject.SetActive(used);
            icons[i].gameObject.SetActive(used);
            if (!used)
            {
                continue;
            }

            segments[i].fillAmount = (sector - gap) / 360f;
            segments[i].rectTransform.localRotation = Quaternion.Euler(0f, 0f, -(i * sector - sector / 2f + gap / 2f));
            float angle = i * sector * Mathf.Deg2Rad;
            icons[i].rectTransform.anchoredPosition = new Vector2(Mathf.Sin(angle), Mathf.Cos(angle)) * iconRadius;
            icons[i].sprite = GetIconSprite(openCommands[i].Icon);
        }
    }

    private void UpdateSelection()
    {
        Vector3 delta = QuestInspectionInput.Position.ReadValue<Vector3>() - originPosition;
        Camera cam = Camera.main;
        Transform trackingOrigin = cam != null ? cam.transform.parent : null;
        Vector3 worldDelta = trackingOrigin != null ? trackingOrigin.TransformVector(delta) : delta;
        Vector2 flat = new Vector2(Vector3.Dot(worldDelta, menuRoot.right), Vector3.Dot(worldDelta, menuRoot.up));

        int index = -1;
        if (flat.magnitude >= selectionDeadZone)
        {
            float degrees = Mathf.Repeat(Mathf.Atan2(flat.x, flat.y) * Mathf.Rad2Deg, 360f);
            float sector = 360f / openCommands.Count;
            index = Mathf.RoundToInt(degrees / sector) % openCommands.Count;
        }

        if (index != selectedIndex)
        {
            selectedIndex = index;
            ApplyHighlight();
        }
    }

    private void Close(bool runSelection)
    {
        if (!isOpen)
        {
            return;
        }

        isOpen = false;
        menuRoot.gameObject.SetActive(false);
        if (runSelection && selectedIndex >= 0 && openCommands[selectedIndex].IsAvailable())
        {
            openCommands[selectedIndex].Run();
        }
    }

    private void ApplyHighlight()
    {
        for (int i = 0; i < openCommands.Count; i++)
        {
            bool selected = i == selectedIndex;
            segments[i].color = selected ? highlightColor : normalColor;
            segments[i].rectTransform.localScale = Vector3.one * (selected ? 1.08f : 1f);
            icons[i].rectTransform.localScale = Vector3.one * (selected ? 1.2f : 1f);
        }
        centerLabel.text = selectedIndex >= 0 ? openCommands[selectedIndex].Label.GetLocalizedString() : string.Empty;
    }

    // World-space canvas with ring segments, icons and a center caption, created once on first use.
    private void BuildMenu()
    {
        if (menuRoot == null)
        {
            var root = new GameObject("RadialMenuCanvas", typeof(Canvas));
            root.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
            menuRoot = root.transform;
            menuRoot.SetParent(transform, false);
            menuRoot.localScale = Vector3.one * CanvasScale;
            ((RectTransform)menuRoot).sizeDelta = new Vector2(OuterRadius * 2f, OuterRadius * 2f);

            ringSprite = MakeSprite(256, (x, y) =>
            {
                float radius = Mathf.Sqrt(x * x + y * y);
                float edge = 2f / 256f;
                float inner = InnerRadius / OuterRadius;
                return Mathf.Clamp01((1f - radius) / edge + 0.5f) * Mathf.Clamp01((radius - inner) / edge + 0.5f);
            });

            var labelObject = new GameObject("Caption", typeof(RectTransform), typeof(TextMeshProUGUI));
            labelObject.transform.SetParent(menuRoot, false);
            centerLabel = labelObject.GetComponent<TextMeshProUGUI>();
            centerLabel.alignment = TextAlignmentOptions.Center;
            centerLabel.fontSize = 22f;
            centerLabel.rectTransform.sizeDelta = new Vector2(InnerRadius * 1.6f, InnerRadius * 1.2f);
        }

        while (segments.Count < Commands.Length)
        {
            Image segment = CreateImage("Segment" + segments.Count, OuterRadius * 2f);
            segment.sprite = ringSprite;
            segment.type = Image.Type.Filled;
            segment.fillMethod = Image.FillMethod.Radial360;
            segment.fillOrigin = (int)Image.Origin360.Top;
            segment.fillClockwise = true;
            segments.Add(segment);
        }
        while (icons.Count < Commands.Length)
        {
            icons.Add(CreateImage("Icon" + icons.Count, IconSize));
        }
        // Keep icons drawn above every segment
        foreach (Image icon in icons)
        {
            icon.transform.SetAsLastSibling();
        }
        centerLabel.transform.SetAsLastSibling();
    }

    private Image CreateImage(string objectName, float size)
    {
        var go = new GameObject(objectName, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(menuRoot, false);
        var image = go.GetComponent<Image>();
        image.raycastTarget = false;
        image.rectTransform.sizeDelta = new Vector2(size, size);
        return image;
    }

    private Sprite GetIconSprite(Icon icon)
    {
        if (!iconSprites.TryGetValue(icon, out Sprite sprite))
        {
            List<Vector2[]> strokes = IconStrokes(icon);
            const float halfWidth = 0.09f;
            sprite = MakeSprite(128, (x, y) =>
            {
                var point = new Vector2(x, y);
                float nearest = float.MaxValue;
                foreach (Vector2[] stroke in strokes)
                {
                    for (int i = 0; i < stroke.Length - 1; i++)
                    {
                        nearest = Mathf.Min(nearest, DistanceToSegment(point, stroke[i], stroke[i + 1]));
                    }
                }
                return Mathf.Clamp01((halfWidth - nearest) / (2f / 128f) + 0.5f);
            });
            iconSprites[icon] = sprite;
        }
        return sprite;
    }

    // Icons are polylines in a -1..1 square, rasterized to white-on-transparent sprites.
    private static List<Vector2[]> IconStrokes(Icon icon)
    {
        var strokes = new List<Vector2[]>();
        switch (icon)
        {
            case Icon.Close:
                strokes.Add(new[] { new Vector2(-0.6f, -0.6f), new Vector2(0.6f, 0.6f) });
                strokes.Add(new[] { new Vector2(-0.6f, 0.6f), new Vector2(0.6f, -0.6f) });
                break;
            case Icon.CloseCatalog:
                AddCatalogSheet(strokes);
                strokes.Add(new[] { new Vector2(-0.2f, -0.15f), new Vector2(0.2f, 0.25f) });
                strokes.Add(new[] { new Vector2(-0.2f, 0.25f), new Vector2(0.2f, -0.15f) });
                break;
            case Icon.OpenCatalog:
                AddCatalogSheet(strokes);
                for (float y = 0.3f; y >= -0.3f; y -= 0.3f)
                {
                    strokes.Add(new[] { new Vector2(-0.25f, y), new Vector2(0.25f, y) });
                }
                break;
            case Icon.Resize:
                AddArrow(strokes, new Vector2(1f, 1f).normalized, 0.1f, 0.85f);
                AddArrow(strokes, new Vector2(-1f, -1f).normalized, 0.1f, 0.85f);
                break;
            case Icon.Explode:
                foreach (Vector2 direction in new[] { new Vector2(1f, 1f), new Vector2(-1f, 1f),
                    new Vector2(1f, -1f), new Vector2(-1f, -1f) })
                {
                    AddArrow(strokes, direction.normalized, 0.25f, 0.85f);
                }
                break;
            case Icon.StructureMode:
                AddSquare(strokes, Vector2.zero, 0.6f);
                strokes.Add(new[] { new Vector2(-0.6f, 0f), new Vector2(0.6f, 0f) });
                strokes.Add(new[] { new Vector2(0f, -0.6f), new Vector2(0f, 0.6f) });
                break;
            case Icon.PartMode:
                AddSquare(strokes, Vector2.zero, 0.35f);
                break;
            case Icon.ConnectionMode:
                AddSquare(strokes, new Vector2(-0.5f, -0.5f), 0.3f);
                AddSquare(strokes, new Vector2(0.5f, 0.5f), 0.3f);
                strokes.Add(new[] { new Vector2(-0.2f, -0.2f), new Vector2(0.2f, 0.2f) });
                break;
            case Icon.Reset:
                // Open circle drawn clockwise from bottom-right around to the upper right, ending in an arrowhead
                const float radius = 0.55f;
                const float startDegrees = 330f;
                const float endDegrees = 40f;
                var arc = new List<Vector2>();
                for (int i = 0; i <= 32; i++)
                {
                    float angle = Mathf.Lerp(startDegrees, endDegrees, i / 32f) * Mathf.Deg2Rad;
                    arc.Add(new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius);
                }
                strokes.Add(arc.ToArray());
                float end = endDegrees * Mathf.Deg2Rad;
                AddArrowHead(strokes, arc[arc.Count - 1], new Vector2(Mathf.Sin(end), -Mathf.Cos(end)));
                break;
        }
        return strokes;
    }

    private static void AddCatalogSheet(List<Vector2[]> strokes)
    {
        strokes.Add(new[]
        {
            new Vector2(-0.5f, -0.75f), new Vector2(-0.5f, 0.75f), new Vector2(0.5f, 0.75f),
            new Vector2(0.5f, -0.75f), new Vector2(-0.5f, -0.75f)
        });
    }

    private static void AddSquare(List<Vector2[]> strokes, Vector2 center, float halfSize)
    {
        strokes.Add(new[]
        {
            center + new Vector2(-halfSize, -halfSize), center + new Vector2(-halfSize, halfSize),
            center + new Vector2(halfSize, halfSize), center + new Vector2(halfSize, -halfSize),
            center + new Vector2(-halfSize, -halfSize)
        });
    }

    private static void AddArrow(List<Vector2[]> strokes, Vector2 direction, float from, float to)
    {
        strokes.Add(new[] { direction * from, direction * to });
        AddArrowHead(strokes, direction * to, direction);
    }

    private static void AddArrowHead(List<Vector2[]> strokes, Vector2 tip, Vector2 direction)
    {
        Vector2 back = tip - direction * 0.3f;
        Vector2 side = new Vector2(-direction.y, direction.x) * 0.25f;
        strokes.Add(new[] { back + side, tip, back - side });
    }

    private static float DistanceToSegment(Vector2 point, Vector2 a, Vector2 b)
    {
        Vector2 ab = b - a;
        float t = Mathf.Clamp01(Vector2.Dot(point - a, ab) / ab.sqrMagnitude);
        return Vector2.Distance(point, a + ab * t);
    }

    // alphaAt receives coordinates in -1..1 across the texture and returns white-tinted opacity.
    private static Sprite MakeSprite(int size, Func<float, float, float> alphaAt)
    {
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear
        };
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float alpha = alphaAt((x + 0.5f) / size * 2f - 1f, (y + 0.5f) / size * 2f - 1f);
                texture.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
            }
        }
        texture.Apply();
        return Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
    }
}
