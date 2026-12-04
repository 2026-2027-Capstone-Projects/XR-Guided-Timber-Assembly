using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Localization;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

/// <summary>
/// A world-space parts catalog (see <see cref="PartCatalogView"/> for its contents). It is opened and closed from the
/// radial menu in Structure mode. Opening starts a placing sequence: a ghost of the panel follows the dominant
/// controller's ray and the off-hand trigger drops it there. Once placed it stays put but turns to face the user,
/// and it remains in every mode until closed from the radial menu. While placed, the dominant ray points at its
/// buttons, the dominant trigger clicks, and holding the trigger on the scrollbar drags the list.
/// </summary>
public class PartCatalogPanel : MonoBehaviour
{
    private const string TableName = "InspectionMessages";
    private const float CanvasScale = 0.002f;
    private const float PanelWidth = 700f;
    private const float PanelHeight = 760f;
    private const float PlacingAlpha = 0.5f;

    private static PartCatalogPanel instance;

    [SerializeField, Min(0.3f)] private float defaultPlacementDistance = 1.5f;
    [SerializeField, Min(0.3f)] private float maxPlacementDistance = 6f;
    [SerializeField, Min(0f)] private float surfaceOffset = 0.05f;
    [SerializeField] private Color backgroundColor = new Color(0.08f, 0.08f, 0.1f, 0.95f);

    private RectTransform panel;
    private CanvasGroup group;
    private BoxCollider blocker;
    private PartCatalogView view;
    private bool isPlacing;
    private Transform rayOrigin;
    private bool rayOriginLeftHanded;

    /// <summary>True while the catalog is being placed or is placed in the world.</summary>
    public static bool Exists => instance != null && instance.panel != null && instance.panel.gameObject.activeSelf;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Create()
    {
        if (instance == null)
        {
            DontDestroyOnLoad(new GameObject("PartCatalogPanel", typeof(PartCatalogPanel)));
        }
    }

    private void Awake()
    {
        instance = this;
    }

    private void OnDestroy()
    {
        if (instance == this)
        {
            instance = null;
        }
    }

    /// <summary>Shows the catalog and starts the placing sequence.</summary>
    public static void Open()
    {
        if (instance != null && !Exists)
        {
            instance.BeginPlacing();
        }
    }

    public static void Close()
    {
        if (instance != null)
        {
            instance.Hide();
        }
    }

    private void Update()
    {
        Camera cam = Camera.main;
        if (!Exists || cam == null || !QuestInspectionInput.IsAvailable || !QuestInspectionInput.HasHandedness)
        {
            return;
        }

        Ray ray = DominantRay(cam);
        if (isPlacing)
        {
            UpdatePlacing(ray);
        }
        else
        {
            view.Tick(ray, QuestInspectionInput.Trigger.WasPressedThisFrame(), QuestInspectionInput.Trigger.IsPressed());
        }
        FaceUser(cam);
    }

    private void BeginPlacing()
    {
        BuildPanel();
        group.alpha = PlacingAlpha;
        blocker.enabled = false;
        isPlacing = true;
        panel.gameObject.SetActive(true);
        view.Show();
        CameraNotification.ShowOnMainCamera(new LocalizedString(TableName, "CatalogPlaceHint"));
    }

    private void Hide()
    {
        isPlacing = false;
        if (panel != null)
        {
            view.Hide();
            panel.gameObject.SetActive(false);
        }
    }

    // Uses the dominant interactor's own ray origin so the catalog is aimed where the visible ray points; the raw
    // controller pose points along the grip, which is tilted away from the aim direction on Quest.
    private Ray DominantRay(Camera cam)
    {
        if (rayOrigin == null || rayOriginLeftHanded != QuestInspectionInput.IsLeftHanded)
        {
            rayOriginLeftHanded = QuestInspectionInput.IsLeftHanded;
            rayOrigin = FindDominantRayOrigin();
        }
        if (rayOrigin != null)
        {
            return new Ray(rayOrigin.position, rayOrigin.forward);
        }

        Transform trackingOrigin = cam.transform.parent;
        Vector3 origin = QuestInspectionInput.Position.ReadValue<Vector3>();
        Vector3 direction = QuestInspectionInput.Rotation.ReadValue<Quaternion>() * Vector3.forward;
        if (trackingOrigin != null)
        {
            origin = trackingOrigin.TransformPoint(origin);
            direction = trackingOrigin.TransformDirection(direction);
        }
        return new Ray(origin, direction);
    }

    private static Transform FindDominantRayOrigin()
    {
        InteractorHandedness dominant = QuestInspectionInput.IsLeftHanded
            ? InteractorHandedness.Left : InteractorHandedness.Right;
        foreach (XRBaseInputInteractor interactor in FindObjectsByType<XRBaseInputInteractor>(FindObjectsSortMode.None))
        {
            if (interactor.handedness != dominant)
            {
                continue;
            }

            if (interactor is NearFarInteractor nearFar && nearFar.curveOrigin != null)
            {
                return nearFar.curveOrigin;
            }
            if (interactor is XRRayInteractor ray)
            {
                return ray.rayOriginTransform;
            }
        }
        return null;
    }

    // The ghost rides the dominant ray; the off-hand trigger confirms and the off-hand upper button cancels.
    private void UpdatePlacing(Ray ray)
    {
        if (QuestInspectionInput.Close.WasPressedThisFrame())
        {
            Hide();
            return;
        }

        panel.position = Physics.Raycast(ray, out RaycastHit hit, maxPlacementDistance,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
            ? hit.point + hit.normal * surfaceOffset
            : ray.GetPoint(defaultPlacementDistance);

        if (QuestInspectionInput.OffHandTrigger.WasPressedThisFrame())
        {
            isPlacing = false;
            group.alpha = 1f;
            blocker.enabled = true;
        }
    }

    // Yaw-only so the panel stays upright while always turning toward the user.
    private void FaceUser(Camera cam)
    {
        Vector3 away = panel.position - cam.transform.position;
        away.y = 0f;
        if (away.sqrMagnitude > 0.0001f)
        {
            panel.rotation = Quaternion.LookRotation(away);
        }
    }

    private void BuildPanel()
    {
        if (panel != null)
        {
            return;
        }

        var root = new GameObject("PartCatalogCanvas", typeof(Canvas), typeof(CanvasGroup), typeof(Image),
            typeof(BoxCollider));
        root.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
        root.GetComponent<Image>().color = backgroundColor;
        group = root.GetComponent<CanvasGroup>();
        group.interactable = false;
        group.blocksRaycasts = false;
        panel = (RectTransform)root.transform;
        panel.SetParent(transform, false);
        panel.sizeDelta = new Vector2(PanelWidth, PanelHeight);
        panel.localScale = Vector3.one * CanvasScale;

        // Stops XR rays at the panel so clicking it never selects frame parts behind it
        blocker = root.GetComponent<BoxCollider>();
        blocker.size = new Vector3(PanelWidth, PanelHeight, 4f);

        view = new PartCatalogView(panel);
        root.SetActive(false);
    }
}
