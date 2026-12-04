using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Localization;
using UnityEngine.UI;
using TMPro;
using System.Collections.Generic;
using Unity.XR.CoreUtils;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Jump;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Movement;

public class PopupUIManager : MonoBehaviour
{
    public static PopupUIManager Instance { get; private set; }
    public event System.Action PopupClosed;

    [SerializeField] private GameObject _anchorObject;
    [SerializeField] private GameObject popupPanel;
    [SerializeField] private TMP_Text popupTextHeader;
    [SerializeField] private TMP_Text popupTextBody;
    [SerializeField] private TMP_Text popupTextIdentifier;
    [SerializeField] private Button closeButton;
    [Header("Controller Anchor")]
    [SerializeField] private Vector3 leftControllerLocalPosition = new Vector3(0f, 0.12f, 0.2f);
    [SerializeField, Min(0.001f)] private float popupScale = 0.0025f;

    private LocalizedString currentLocalizedStringHeader;
    private LocalizedString currentLocalizedStringBody;
    private XRHoverOutline currentActiveOutline;
    private XRInspectablePart currentInspectablePart;
    public bool HasActiveInspection => currentInspectablePart != null;
    private Connection currentInspectableConnection;
    private Connection parentConnection;
    public bool HasActiveConnection => currentInspectableConnection != null;
    public bool HasConnectionContext => currentInspectableConnection != null || parentConnection != null;
    public bool IsIdle => !HasActiveInspection && !HasActiveConnection;

    public void ToggleConnectionExplosion()
    {
        if (currentInspectableConnection != null)
        {
            currentInspectableConnection.ToggleExploded();
        }
    }

    public bool IsInspecting(XRInspectablePart part)
    {
        return currentInspectablePart != null && currentInspectablePart == part;
    }

    private GameObject handednessPrompt;
    private TMP_Text handednessPromptText;
    private LocalizedString handednessPromptString;
    private readonly List<Behaviour> suspendedJumpProviders = new List<Behaviour>();
    private readonly List<Behaviour> suspendedGrabProviders = new List<Behaviour>();
    private bool warnedAboutMissingCamera;
    private bool needsOffHandAttach;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;

        if (QuestInspectionInput.HasHandedness)
        {
            AttachToOffHand();
        }
        closeButton.onClick.AddListener(ClosePopup);
        popupPanel.SetActive(false);
    }

    private void Start()
    {
        if (!QuestInspectionInput.HasHandedness)
        {
            SuspendLocomotion(suspendedJumpProviders, false);
            EnsureHandednessPrompt();
        }
    }

    private void Update()
    {
        if (!QuestInspectionInput.HasHandedness)
        {
            EnsureHandednessPrompt();
            if (!QuestInspectionInput.IsAvailable)
            {
                return;
            }

            Keyboard keyboard = Keyboard.current;
            bool keyboardLeft = keyboard != null && keyboard.lKey.wasPressedThisFrame;
            bool keyboardRight = keyboard != null && keyboard.rKey.wasPressedThisFrame;
            if (TryChooseHand(keyboardLeft, keyboardRight,
                QuestInspectionInput.ChooseLeft.WasPressedThisFrame(),
                QuestInspectionInput.ChooseRight.WasPressedThisFrame(), out bool leftHanded))
            {
                QuestInspectionInput.SetHandedness(leftHanded);
                HideHandednessPrompt();
                AttachToOffHand();
            }
            return;
        }

        if (needsOffHandAttach)
        {
            AttachToOffHand();
        }

        if (!HasActiveInspection && QuestInspectionInput.IsAvailable &&
            !QuestInspectionInput.ChooseLeft.IsPressed() && !QuestInspectionInput.ChooseRight.IsPressed())
        {
            RestoreLocomotion(suspendedJumpProviders);
        }
        if (IsIdle && QuestInspectionInput.IsAvailable && !QuestInspectionInput.Grip.IsPressed())
        {
            RestoreLocomotion(suspendedGrabProviders);
        }

        if (HasActiveInspection && QuestInspectionInput.IsAvailable && QuestInspectionInput.Close.WasPressedThisFrame())
        {
            ClosePopup();
            return;
        }

        // Desktop/editor shortcut for closing the popup and returning to the structure
        if (popupPanel.activeSelf && Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
        {
            ClosePopup();
        }
    }

    private static bool TryChooseHand(bool keyboardLeft, bool keyboardRight,
        bool controllerLeft, bool controllerRight, out bool leftHanded)
    {
        if (keyboardLeft != keyboardRight)
        {
            leftHanded = keyboardLeft;
            return true;
        }

        if (!keyboardLeft && !keyboardRight && controllerLeft != controllerRight)
        {
            leftHanded = controllerLeft;
            return true;
        }

        leftHanded = false;
        return false;
    }

    private void AttachToOffHand()
    {
        transform.localScale = Vector3.one * popupScale;

        string controllerName = QuestInspectionInput.IsLeftHanded ? "Right Controller" : "Left Controller";
        GameObject controller = _anchorObject != null && _anchorObject.name == controllerName
            ? _anchorObject : FindOffHandController(controllerName);
        if (controller == null)
        {
            // Retried from Update: the rig only activates a controller object once it is tracked
            needsOffHandAttach = true;
            return;
        }

        needsOffHandAttach = false;
        transform.SetParent(controller.transform, false);
        Vector3 position = leftControllerLocalPosition;
        if (QuestInspectionInput.IsLeftHanded)
        {
            position.x = -position.x;
        }
        transform.localPosition = position;
        transform.localRotation = Quaternion.identity;
    }

    // GameObject.Find skips inactive objects, and the rig's input modality manager toggles controller objects.
    private static GameObject FindOffHandController(string controllerName)
    {
        Camera mainCamera = Camera.main;
        XROrigin origin = mainCamera != null ? mainCamera.GetComponentInParent<XROrigin>() : null;
        if (origin != null)
        {
            foreach (Transform child in origin.GetComponentsInChildren<Transform>(true))
            {
                if (child.name == controllerName)
                    return child.gameObject;
            }
        }
        return GameObject.Find(controllerName);
    }

    private void EnsureHandednessPrompt()
    {
        if (handednessPrompt != null)
        {
            return;
        }

        Camera mainCamera = Camera.main;
        if (mainCamera == null)
        {
            if (!warnedAboutMissingCamera)
            {
                Debug.LogError("Cannot display the handedness prompt because no MainCamera was found.", this);
                warnedAboutMissingCamera = true;
            }
            return;
        }

        SuspendLocomotion(suspendedJumpProviders, false);
        handednessPrompt = new GameObject("Handedness Prompt", typeof(RectTransform), typeof(Canvas), typeof(Image));
        handednessPrompt.transform.SetParent(mainCamera.transform, false);
        handednessPrompt.transform.localPosition = new Vector3(0f, 0f, 1.3f);
        handednessPrompt.transform.localScale = Vector3.one * 0.0014f;
        handednessPrompt.GetComponent<RectTransform>().sizeDelta = new Vector2(800f, 300f);
        Canvas canvas = handednessPrompt.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        handednessPrompt.GetComponent<Image>().color = new Color(0.08f, 0.1f, 0.12f, 0.95f);
        handednessPrompt.GetComponent<Image>().raycastTarget = false;

        GameObject textObject = new GameObject("Prompt Text", typeof(RectTransform), typeof(TextMeshProUGUI));
        textObject.transform.SetParent(handednessPrompt.transform, false);
        RectTransform textRect = textObject.GetComponent<RectTransform>();
        textRect.anchorMin = Vector2.zero;
        textRect.anchorMax = Vector2.one;
        textRect.offsetMin = new Vector2(20f, 20f);
        textRect.offsetMax = new Vector2(-20f, -20f);
        handednessPromptText = textObject.GetComponent<TextMeshProUGUI>();
        handednessPromptText.fontSize = 34f;
        handednessPromptText.alignment = TextAlignmentOptions.Center;
        handednessPromptText.raycastTarget = false;

        handednessPromptString = new LocalizedString(PartInfo.NamesTable, "HandednessPrompt");
        handednessPromptString.StringChanged += UpdateHandednessPrompt;
    }

    private void UpdateHandednessPrompt(string text)
    {
        if (handednessPromptText != null)
        {
            handednessPromptText.text = text;
        }
    }

    private void HideHandednessPrompt()
    {
        if (handednessPromptString != null)
        {
            handednessPromptString.StringChanged -= UpdateHandednessPrompt;
            handednessPromptString = null;
        }
        if (handednessPrompt != null)
        {
            Destroy(handednessPrompt);
            handednessPrompt = null;
            handednessPromptText = null;
        }
    }

    private void SuspendLocomotion(List<Behaviour> suspended, bool grab)
    {
        if (suspended.Count != 0)
        {
            return;
        }
        Camera mainCamera = Camera.main;
        XROrigin origin = mainCamera != null ? mainCamera.GetComponentInParent<XROrigin>() : null;
        if (origin == null)
        {
            return;
        }
        if (grab)
        {
            foreach (GrabMoveProvider provider in origin.GetComponentsInChildren<GrabMoveProvider>(true))
                SuspendProvider(provider, suspended);
            foreach (TwoHandedGrabMoveProvider provider in origin.GetComponentsInChildren<TwoHandedGrabMoveProvider>(true))
                SuspendProvider(provider, suspended);
        }
        else
        {
            foreach (JumpProvider provider in origin.GetComponentsInChildren<JumpProvider>(true))
                SuspendProvider(provider, suspended);
        }
    }

    private static void SuspendProvider(Behaviour provider, List<Behaviour> suspended)
    {
        if (provider.isActiveAndEnabled)
        {
            suspended.Add(provider);
            provider.enabled = false;
        }
    }

    private static void RestoreLocomotion(List<Behaviour> suspended)
    {
        foreach (Behaviour provider in suspended)
        {
            if (provider != null)
                provider.enabled = true;
        }
        suspended.Clear();
    }

    /// <summary>
    ///     Updates and displays the popup with <paramref name="sourcePart"/>'s name, unique ID, and description, using <see cref="XRInspectablePart"/> methods.
    /// </summary>
    /// <param name="sourcePart">
    ///     The part to display info for and to highlight while this popup is open,
    ///     <para/>
    ///     Highlighting requires an XRHoverOutline component
    /// </param>
    public void ShowPopup(XRInspectablePart sourcePart)
    {
        // A part opened from a connection keeps that connection open (it is restored when the part closes)
        Connection layerBelow = currentInspectableConnection != null ? currentInspectableConnection : parentConnection;
        currentInspectableConnection = null;
        ClearCurrentState();
        parentConnection = layerBelow;

        if (sourcePart == null)
        {
            Debug.LogWarning("Cannot show popup because the provided source part is null.");
            return;
        }

        SuspendLocomotion(suspendedJumpProviders, false);
        SuspendLocomotion(suspendedGrabProviders, true);
        currentInspectablePart = sourcePart;
        (currentActiveOutline = sourcePart.HoverOutline)?.SetSelectedOutline(true);

        // Subscribing to StringChanged automatically triggers an asynchronous fetch 
        // and invokes UpdateText immediately upon completion, as well as whenever the active Locale changes.
        currentLocalizedStringHeader = sourcePart.PartName;
        currentLocalizedStringHeader.StringChanged += UpdateHeader;
        currentLocalizedStringBody = sourcePart.PartDescription;
        currentLocalizedStringBody.StringChanged += UpdateBody;

        // Set the part identifier text based on the part identifier and unique identifier
        popupTextIdentifier.text = sourcePart.UniqueID;
        popupPanel.SetActive(true);
    }

    /// <summary>
    ///     Updates and displays the popup with <paramref name="sourcePart"/>'s name, unique ID, and description, using <see cref="XRInspectablePart"/> methods.
    /// </summary>
    /// <param name="sourcePart">
    ///     The part to display info for and to highlight while this popup is open,
    ///     <para/>
    ///     Highlighting requires an XRHoverOutline component
    /// </param>
    public void ShowPopup(Connection sourceConnection)
    {
        ClearCurrentState();

        if (sourceConnection == null)
        {
            Debug.LogWarning("Cannot show popup because the provided source connection is null.");
            return;
        }

        SuspendLocomotion(suspendedGrabProviders, true);
        currentInspectableConnection = sourceConnection;
        currentActiveOutline = sourceConnection.HoverOutline;

        if (currentActiveOutline != null)
        {
            currentActiveOutline.SetSelectedOutline(true);
        }

        // Subscribing to StringChanged automatically triggers an asynchronous fetch 
        // and invokes UpdateText immediately upon completion, as well as whenever the active Locale changes.
        currentLocalizedStringHeader = sourceConnection.Name;
        currentLocalizedStringHeader.StringChanged += UpdateHeader;
        currentLocalizedStringBody = sourceConnection.Description;
        currentLocalizedStringBody.StringChanged += UpdateBody;

        // Set the part identifier text based on the part identifier and unique identifier
        popupTextIdentifier.text = sourceConnection.UniqueID.ToString();
        popupPanel.SetActive(true);
    }

    /// <summary>
    ///     Updates and displays the popup with a localized <paramref name="header"/>, localized <paramref name="body"/>, and optional <paramref name="identifier"/>.
    /// </summary>
    /// <param name="header">
    ///     LocalizedString for the text to display across the top of the popup.
    /// </param>
    /// <param name="body">
    ///     LocalizedString for the text to display in the body of the popup.
    /// </param>
    /// <param name="identifier">
    ///     Optional string to display in the right-justified "identifier" text-area below the closeButton of the popup.
    /// </param>
    public void ShowPopup(LocalizedString header, LocalizedString body, string identifier = "")
    {
        ClearCurrentState();

        if (header == null)
        {
            popupTextHeader.text = "NO HEADER FOUND";
        }
        else
        {
            currentLocalizedStringHeader = header;
            currentLocalizedStringHeader.StringChanged += UpdateHeader;
        }

        if (body == null)
        {
            popupTextBody.text = "NO BODY FOUND";
        }
        else
        {
            currentLocalizedStringBody = body;
            currentLocalizedStringBody.StringChanged += UpdateBody;
        }

        popupTextIdentifier.text = identifier; // Allow identifier to be any arbitrary string, since this overload is not tied to PartInfo.ID or XRInspectablePart.

        popupPanel.SetActive(true);
    }

    /// <summary>
    /// Closes the current panel. A part opened from a connection returns to that connection's panel instead.
    /// </summary>
    public void ClosePopup()
    {
        Connection returnTo = currentInspectablePart != null ? parentConnection : null;
        parentConnection = null;
        ClearCurrentState();

        if (returnTo != null && returnTo.IsInspecting)
        {
            ShowPopup(returnTo);
            return;
        }

        popupPanel.SetActive(false);
    }

    /// <summary>
    /// Closes the current panel and any connection kept open beneath it.
    /// </summary>
    public void CloseAll()
    {
        Connection layerBelow = parentConnection;
        parentConnection = null;
        ClosePopup();
        if (layerBelow != null)
        {
            layerBelow.EndInspection();
        }
    }

    private void UpdateHeader(string translatedValue)
    {
        popupTextHeader.text = translatedValue;
    }

    private void UpdateBody(string translatedValue)
    {
        popupTextBody.text = translatedValue;
    }

    private void ClearCurrentState()
    {
        // Unsubscribe from the header string
        if (currentLocalizedStringHeader != null)
        {
            currentLocalizedStringHeader.StringChanged -= UpdateHeader;
            currentLocalizedStringHeader = null;
        }
        // Unsubscribe from the body string
        if (currentLocalizedStringBody != null)
        {
            currentLocalizedStringBody.StringChanged -= UpdateBody;
            currentLocalizedStringBody = null;
        }
        // Clear the outline
        if (currentActiveOutline != null)
        {
            currentActiveOutline.SetSelectedOutline(false);
            currentActiveOutline = null;
        }
        if (currentInspectablePart != null)
        {
            currentInspectablePart.EndInspection();
            currentInspectablePart = null;
        }
        if (currentInspectableConnection != null)
        {
            currentInspectableConnection.EndInspection();
            currentInspectableConnection = null;
        }
        // Lets listeners (e.g. the dimensions panel) hide when the part is closed or another is selected
        PopupClosed?.Invoke();
    }

    private void OnDisable()
    {
        if (HasActiveInspection)
        {
            ClosePopup();
        }
        HideHandednessPrompt();
        RestoreLocomotion(suspendedJumpProviders);
        RestoreLocomotion(suspendedGrabProviders);
    }

    private void OnDestroy()
    {
        if (closeButton != null)
        {
            closeButton.onClick.RemoveListener(ClosePopup);
        }
        if (Instance == this)
        {
            Instance = null;
        }
    }
}
