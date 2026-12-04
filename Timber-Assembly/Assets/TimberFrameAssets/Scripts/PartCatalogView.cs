using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.Localization;
using UnityEngine.UI;

/// <summary>
/// The contents of the parts catalog: four tabs (Structure, Connections, Parts, Totals), a scrolling list, and a
/// detail area. Selecting a list entry highlights the matching object in the scene yellow and shows its description.
/// Clicks and scrollbar dragging come from <see cref="Tick"/>, which hit-tests a controller ray against the buttons.
/// </summary>
public sealed class PartCatalogView
{
    private enum Tab { Structure, Connections, Parts, Totals }

    private sealed class Clickable
    {
        public RectTransform Rect;
        public Image Background;
        public Color Normal;
        public Action OnClick;
    }

    private const string TableName = "InspectionMessages";
    private const float TabHeight = 64f;
    private const float DetailHeight = 190f;
    private const float RowHeight = 100f;
    private const float Margin = 16f;
    private const float ScrollbarWidth = 36f;
    private const float MinHandleHeight = 48f;
    private static readonly Color HandleColor = new Color(0.55f, 0.55f, 0.6f, 1f);
    private static readonly Color TabColor = new Color(0.2f, 0.2f, 0.24f, 1f);
    private static readonly Color RowColor = new Color(0.17f, 0.17f, 0.2f, 1f);
    private static readonly Color ActiveColor = new Color(0.95f, 0.8f, 0.1f, 1f);
    private static readonly Color HoverTint = new Color(0.4f, 0.4f, 0.45f, 1f);

    private readonly RectTransform root;
    private readonly RectTransform viewport;
    private readonly RectTransform content;
    private readonly RectTransform pointer;
    private readonly TMP_Text detail;
    private readonly List<Clickable> tabButtons = new List<Clickable>();
    private readonly List<Clickable> rows = new List<Clickable>();
    private readonly List<XRHoverOutline> highlighted = new List<XRHoverOutline>();
    private Tab tab = Tab.Structure;
    private PartInfo.ID? category;
    private Clickable hovered;
    private Clickable selectedRow;
    private float scroll;
    private bool dragging;
    private float grabOffset;
    private readonly RectTransform track;
    private readonly RectTransform handle;
    private readonly Image handleImage;

    public PartCatalogView(RectTransform root)
    {
        this.root = root;
        Rect size = root.rect;

        string[] tabKeys = { "CatalogTabStructure", "CatalogTabConnections", "CatalogTabParts", "CatalogTabTotals" };
        float tabWidth = (size.width - Margin * 2f) / tabKeys.Length;
        for (int i = 0; i < tabKeys.Length; i++)
        {
            Tab target = (Tab)i;
            RectTransform rect = NewBox("Tab" + i, root, TabColor, out Image image);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
            rect.sizeDelta = new Vector2(tabWidth - 6f, TabHeight);
            rect.anchoredPosition = new Vector2(Margin + tabWidth * i, -Margin);
            NewText("Label", rect, 26f, FontStyles.Bold, TextAlignmentOptions.Center, Vector2.zero, Vector2.one)
                .text = Localize(tabKeys[i]);
            tabButtons.Add(new Clickable { Rect = rect, Background = image, Normal = TabColor, OnClick = () => SelectTab(target) });
        }

        viewport = NewBox("Viewport", root, new Color(0.1f, 0.1f, 0.12f, 1f), out _);
        viewport.gameObject.AddComponent<RectMask2D>();
        viewport.anchorMin = Vector2.zero;
        viewport.anchorMax = Vector2.one;
        viewport.offsetMin = new Vector2(Margin, Margin + DetailHeight + Margin);
        viewport.offsetMax = new Vector2(-(Margin + ScrollbarWidth + 8f), -(Margin + TabHeight + Margin));

        track = NewBox("ScrollTrack", root, new Color(0.1f, 0.1f, 0.12f, 1f), out _);
        track.anchorMin = new Vector2(1f, 0f);
        track.anchorMax = new Vector2(1f, 1f);
        track.offsetMin = new Vector2(-(Margin + ScrollbarWidth), Margin + DetailHeight + Margin);
        track.offsetMax = new Vector2(-Margin, -(Margin + TabHeight + Margin));
        handle = NewBox("ScrollHandle", track, HandleColor, out handleImage);
        handle.anchorMin = new Vector2(0f, 1f);
        handle.anchorMax = Vector2.one;
        handle.pivot = new Vector2(0.5f, 1f);
        handle.sizeDelta = new Vector2(0f, MinHandleHeight);

        content = NewRect("Content", viewport);
        content.anchorMin = new Vector2(0f, 1f);
        content.anchorMax = Vector2.one;
        content.pivot = new Vector2(0.5f, 1f);
        content.sizeDelta = Vector2.zero;

        RectTransform detailBox = NewBox("Detail", root, new Color(0.12f, 0.12f, 0.15f, 1f), out _);
        detailBox.anchorMin = Vector2.zero;
        detailBox.anchorMax = new Vector2(1f, 0f);
        detailBox.pivot = new Vector2(0.5f, 0f);
        detailBox.offsetMin = new Vector2(Margin, Margin);
        detailBox.offsetMax = new Vector2(-Margin, Margin + DetailHeight);
        detail = NewText("Text", detailBox, 24f, FontStyles.Normal, TextAlignmentOptions.TopLeft, Vector2.zero, Vector2.one);
        detail.rectTransform.offsetMin = new Vector2(12f, 8f);
        detail.rectTransform.offsetMax = new Vector2(-12f, -8f);
        detail.overflowMode = TextOverflowModes.Ellipsis;

        pointer = NewBox("Pointer", root, new Color(1f, 0.2f, 0.2f, 1f), out _);
        pointer.sizeDelta = new Vector2(14f, 14f);
        pointer.gameObject.SetActive(false);
    }

    public void Show()
    {
        SelectTab(Tab.Structure);
    }

    public void Hide()
    {
        ClearHighlight();
    }

    /// <summary>
    /// Hit-tests the controller ray against the panel, then applies hover, click and scrollbar dragging.
    /// <paramref name="pressed"/> is true on the frame the trigger goes down and <paramref name="held"/> while it stays down.
    /// </summary>
    public void Tick(Ray ray, bool pressed, bool held)
    {
        hovered = null;
        pointer.gameObject.SetActive(false);
        bool overHandle = false;
        bool click = false;

        bool hasPoint = new Plane(root.forward, root.position).Raycast(ray, out float distance);
        Vector3 point = hasPoint ? ray.GetPoint(distance) : Vector3.zero;

        // A drag keeps following the ray even when it slides off the track, until the trigger is released
        if (dragging && (!held || !hasPoint))
        {
            dragging = false;
        }
        if (dragging)
        {
            DragTo(point);
        }
        else if (hasPoint && root.rect.Contains(root.InverseTransformPoint(point)))
        {
            pointer.localPosition = root.InverseTransformPoint(point);
            pointer.gameObject.SetActive(true);
            overHandle = track.gameObject.activeSelf && track.rect.Contains(track.InverseTransformPoint(point));
            bool inViewport = viewport.rect.Contains(viewport.InverseTransformPoint(point));
            hovered = overHandle ? null : FindHit(tabButtons, point) ?? (inViewport ? FindHit(rows, point) : null);

            if (pressed && overHandle)
            {
                BeginDrag(point);
            }
            else
            {
                click = pressed;
            }
        }

        foreach (Clickable button in tabButtons.Concat(rows))
        {
            Color color = button == selectedRow || (tabButtons.Contains(button) && tabButtons.IndexOf(button) == (int)tab)
                ? ActiveColor : button.Normal;
            button.Background.color = button == hovered ? Color.Lerp(color, HoverTint, 0.4f) : color;
        }
        handleImage.color = dragging ? ActiveColor : overHandle ? HoverTint : HandleColor;

        if (click && hovered != null)
        {
            hovered.OnClick();
        }
    }

    // Grabbing the handle keeps the point under the ray fixed on it; grabbing the bare track centers the handle there.
    private void BeginDrag(Vector3 worldPoint)
    {
        float localY = track.InverseTransformPoint(worldPoint).y;
        float handleTop = track.rect.yMax + handle.anchoredPosition.y;
        bool onHandle = localY <= handleTop && localY >= handleTop - handle.rect.height;
        grabOffset = onHandle ? handleTop - localY : handle.rect.height * 0.5f;
        dragging = true;
        DragTo(worldPoint);
    }

    private void DragTo(Vector3 worldPoint)
    {
        float travel = track.rect.height - handle.rect.height;
        float max = Mathf.Max(0f, content.sizeDelta.y - viewport.rect.height);
        if (travel <= 0f || max <= 0f)
        {
            return;
        }

        float handleTop = track.InverseTransformPoint(worldPoint).y + grabOffset;
        float fraction = Mathf.Clamp01((track.rect.yMax - handleTop) / travel);
        SetScroll(fraction * max);
    }

    private void UpdateScrollbar()
    {
        float contentHeight = content.sizeDelta.y;
        float max = Mathf.Max(0f, contentHeight - viewport.rect.height);
        track.gameObject.SetActive(max > 0f);
        if (max <= 0f)
        {
            return;
        }

        float handleHeight = Mathf.Max(MinHandleHeight, track.rect.height * viewport.rect.height / contentHeight);
        handle.sizeDelta = new Vector2(0f, handleHeight);
        handle.anchoredPosition = new Vector2(0f, -(scroll / max) * (track.rect.height - handleHeight));
    }

    private static Clickable FindHit(List<Clickable> buttons, Vector3 worldPoint)
    {
        return buttons.FirstOrDefault(b => b.Rect.rect.Contains(b.Rect.InverseTransformPoint(worldPoint)));
    }

    private void SelectTab(Tab next)
    {
        tab = next;
        category = null;
        ClearHighlight();
        selectedRow = null;
        detail.text = string.Empty;
        Rebuild();

        if (next == Tab.Structure)
        {
            Select(rows[0], PartCatalog.GetAllParts() ?? Array.Empty<XRInspectablePart>(),
                Localize("RadialStructureMode"), Localize("CatalogStructureDescription"));
        }
    }

    private void Rebuild()
    {
        foreach (Clickable row in rows)
        {
            UnityEngine.Object.Destroy(row.Rect.gameObject);
        }
        rows.Clear();

        switch (tab)
        {
            case Tab.Structure:
                IReadOnlyList<XRInspectablePart> all = PartCatalog.GetAllParts();
                AddRow(Localize("RadialStructureMode"), CatalogThumbnails.Get("Structure",
                    CatalogThumbnails.RenderersOf(all ?? Array.Empty<XRInspectablePart>())), null);
                break;
            case Tab.Connections:
                BuildConnections();
                break;
            case Tab.Parts:
                BuildParts();
                break;
            default:
                BuildTotals();
                break;
        }

        content.sizeDelta = new Vector2(0f, rows.Count * RowHeight);
        SetScroll(0f);
    }

    private void BuildConnections()
    {
        foreach (Connection connection in PartCatalog.GetAllConnections() ?? Array.Empty<Connection>())
        {
            Connection captured = connection;
            Clickable row = AddRow($"{connection.Name.GetLocalizedString()}  ({connection.UniqueID})",
                CatalogThumbnails.Get(connection.Variant.ToString(), CatalogThumbnails.RenderersOf(connection.GetParts())),
                null);
            row.OnClick = () => Select(row, captured.GetParts(), connection.Name.GetLocalizedString(),
                connection.Description.GetLocalizedString());
        }
    }

    private void BuildParts()
    {
        if (category == null)
        {
            foreach (PartInfo.ID id in Enum.GetValues(typeof(PartInfo.ID)))
            {
                IReadOnlyList<XRInspectablePart> parts = PartCatalog.GetAllMatchingParts(id);
                if (id == PartInfo.ID.None || parts.Count == 0)
                {
                    continue;
                }

                PartInfo.ID captured = id;
                AddRow($"{PartInfo.GetName(id).GetLocalizedString()}  x{parts.Count}", ThumbnailOf(id),
                    () =>
                    {
                        category = captured;
                        ClearHighlight();
                        selectedRow = null;
                        detail.text = string.Empty;
                        Rebuild();
                    });
            }
            return;
        }

        AddRow("< " + Localize("CatalogBack"), null, () =>
        {
            category = null;
            ClearHighlight();
            selectedRow = null;
            detail.text = string.Empty;
            Rebuild();
        });
        foreach (XRInspectablePart part in PartCatalog.GetAllMatchingParts(category.Value))
        {
            XRInspectablePart captured = part;
            Clickable row = AddRow(part.uID, ThumbnailOf(category.Value), null);
            row.OnClick = () => Select(row, new[] { captured }, $"{PartInfo.GetName(captured.pID).GetLocalizedString()}  ({captured.uID})",
                PartInfo.GetDescription(captured.pID).GetLocalizedString());
        }
    }

    private void BuildTotals()
    {
        int total = 0;
        foreach (PartInfo.ID id in Enum.GetValues(typeof(PartInfo.ID)))
        {
            int count = PartCatalog.GetAllMatchingParts(id).Count;
            if (id == PartInfo.ID.None || count == 0)
            {
                continue;
            }

            total += count;
            AddRow($"{PartInfo.GetName(id).GetLocalizedString()}  x{count}", ThumbnailOf(id), null);
        }

        detail.text = $"{Localize("CatalogTotalParts")}: {total}\n" +
            $"{Localize("CatalogTotalConnections")}: {(PartCatalog.GetAllConnections()?.Count ?? 0)}";
    }

    private static Texture ThumbnailOf(PartInfo.ID id)
    {
        IReadOnlyList<XRInspectablePart> parts = PartCatalog.GetAllMatchingParts(id);
        return parts.Count == 0 ? null : CatalogThumbnails.Get(id.ToString(), CatalogThumbnails.RenderersOf(parts[0]));
    }

    private void Select(Clickable row, IEnumerable<XRInspectablePart> parts, string title, string description)
    {
        ClearHighlight();
        selectedRow = row;
        foreach (XRInspectablePart part in parts)
        {
            XRHoverOutline outline = part.HoverOutline;
            if (outline != null)
            {
                outline.SetHighlight(true);
                highlighted.Add(outline);
            }
        }
        detail.text = $"<b>{title}</b>\n{description}";
    }

    private void ClearHighlight()
    {
        foreach (XRHoverOutline outline in highlighted)
        {
            if (outline != null)
            {
                outline.SetHighlight(false);
            }
        }
        highlighted.Clear();
    }

    private void SetScroll(float value)
    {
        float max = Mathf.Max(0f, content.sizeDelta.y - viewport.rect.height);
        scroll = Mathf.Clamp(value, 0f, max);
        content.anchoredPosition = new Vector2(0f, scroll);
        UpdateScrollbar();
    }

    private Clickable AddRow(string label, Texture picture, Action onClick)
    {
        RectTransform rect = NewBox("Row" + rows.Count, content, RowColor, out Image image);
        rect.anchorMin = new Vector2(0f, 1f);
        rect.anchorMax = Vector2.one;
        rect.pivot = new Vector2(0.5f, 1f);
        rect.offsetMin = new Vector2(6f, -(rows.Count + 1) * RowHeight + 4f);
        rect.offsetMax = new Vector2(-6f, -rows.Count * RowHeight - 4f);

        float textInset = 12f;
        if (picture != null)
        {
            var go = new GameObject("Picture", typeof(RectTransform), typeof(RawImage));
            go.transform.SetParent(rect, false);
            var raw = go.GetComponent<RawImage>();
            raw.texture = picture;
            raw.raycastTarget = false;
            raw.rectTransform.anchorMin = raw.rectTransform.anchorMax = raw.rectTransform.pivot = new Vector2(0f, 0.5f);
            raw.rectTransform.sizeDelta = new Vector2(RowHeight - 16f, RowHeight - 16f);
            raw.rectTransform.anchoredPosition = new Vector2(8f, 0f);
            textInset = RowHeight + 4f;
        }

        TMP_Text text = NewText("Label", rect, 28f, FontStyles.Normal, TextAlignmentOptions.MidlineLeft, Vector2.zero, Vector2.one);
        text.rectTransform.offsetMin = new Vector2(textInset, 0f);
        text.rectTransform.offsetMax = new Vector2(-8f, 0f);
        text.text = label;

        var row = new Clickable { Rect = rect, Background = image, Normal = RowColor, OnClick = onClick ?? (() => { }) };
        rows.Add(row);
        return row;
    }

    private static string Localize(string key) => new LocalizedString(TableName, key).GetLocalizedString();

    private static RectTransform NewRect(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return (RectTransform)go.transform;
    }

    private static RectTransform NewBox(string name, Transform parent, Color color, out Image image)
    {
        RectTransform rect = NewRect(name, parent);
        image = rect.gameObject.AddComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        return rect;
    }

    private static TMP_Text NewText(string name, Transform parent, float size, FontStyles style,
        TextAlignmentOptions alignment, Vector2 anchorMin, Vector2 anchorMax)
    {
        RectTransform rect = NewRect(name, parent);
        var text = rect.gameObject.AddComponent<TextMeshProUGUI>();
        text.fontSize = size;
        text.fontStyle = style;
        text.alignment = alignment;
        text.raycastTarget = false;
        rect.anchorMin = anchorMin;
        rect.anchorMax = anchorMax;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        return text;
    }
}
