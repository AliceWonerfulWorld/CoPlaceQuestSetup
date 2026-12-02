using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

public class CardTierDetector : MonoBehaviour, UnityEngine.XR.Interaction.Toolkit.Filtering.IXRSelectFilter
{
    public bool canProcess => isActiveAndEnabled;
    private bool CanEditSharedBoard => normalPlacementSync != null && normalPlacementSync.CanLocalEditSharedBoard;
    public bool Process(UnityEngine.XR.Interaction.Toolkit.Interactors.IXRSelectInteractor interactor,
        UnityEngine.XR.Interaction.Toolkit.Interactables.IXRSelectInteractable interactable)
        => CanDrag;

    private bool CanDrag => isActiveAndEnabled && CanEditSharedBoard && !normalPlacementSync.IsResettingSession &&
        !normalPlacementSync.IsLocalInteractionLocked && !normalPlacementSync.IsCardConfirmed(gameObject.name);
    public TierZone PreviewDropTarget => hoveredZone;
    public string CurrentTier { get; private set; } = "Unclassified";

    [SerializeField]
    private ExperimentManager experimentManager;

    [SerializeField]
    private NormalPlacementSync normalPlacementSync;

    // 今カードが入っている可能性のあるTier
    private TierZone candidateZone;

    // 現在カードが実際に配置されているTier
    private TierZone currentZone;

    [Tooltip("Drop targets cached in the scene. The card center determines the nearest valid Tier.")]
    [SerializeField] private TierZone[] placementZones;
    private TierZone hoveredZone;
    private readonly TierZone[] legacyZone = new TierZone[1];
    private Vector3 grabStartPosition;
    private Quaternion grabStartRotation;

    private bool normalConfirmationLocked;
    private bool grabWasEnabled;
    public bool CanConfirmNormalPlacement => grabInteractable != null && !grabInteractable.isSelected;
    internal bool IsLocallyGrabbed => grabInteractable != null && grabInteractable.isSelected;

    private static readonly string[] GrabLabels = { "", "自分が操作中", "相手が操作中", "2人が操作中" };
    private static readonly Color32[] GrabColors = {
        new Color32(), new Color32(101, 169, 237, 255), new Color32(244, 185, 102, 255),
        new Color32(194, 164, 234, 255)
    };
    private RectTransform grabFeedback;
    private UnityEngine.UI.Graphic[] grabAccents;
    private RoundedPanelGraphic grabBadge;
    private TMPro.TMP_Text grabLabel;
    private Renderer cardRenderer;
    private int grabState;

    internal void SetGrabFeedback(bool local, bool remote)
    {
        int state = (local ? 1 : 0) | (remote ? 2 : 0);
        if (state != 0 && (!isActiveAndEnabled || cardRenderer == null || !cardRenderer.enabled)) state = 0;
        if (state == grabState) return;
        grabState = state;
        if (state != 0 && grabFeedback == null) BuildGrabFeedback();
        if (grabFeedback == null) return;
        grabFeedback.gameObject.SetActive(state != 0);
        if (state == 0) return;
        var color = GrabColors[state];
        foreach (var accent in grabAccents) accent.color = color;
        grabBadge.color = Color.Lerp(new Color32(15, 25, 31, 255), color, .12f);
        grabLabel.text = GrabLabels[state];
        grabLabel.color = new Color32(240, 246, 249, 255);
    }

    private void BuildGrabFeedback()
    {
        var mesh = GetComponent<MeshFilter>();
        if (mesh == null || mesh.sharedMesh == null) return;
        var bounds = mesh.sharedMesh.bounds;
        var scale = transform.lossyScale;
        float width = 1000 * Mathf.Abs(scale.x * bounds.size.x);
        float height = 1000 * Mathf.Abs(scale.y * bounds.size.y);
        if (width <= 0 || height <= 0 || Mathf.Abs(scale.z) <= 0) return;
        grabFeedback = FeedbackRect("CardGrabFeedback", transform, Vector2.zero, new Vector2(width, height));
        grabFeedback.localPosition = new Vector3(bounds.center.x, bounds.center.y, bounds.min.z - .003f / Mathf.Abs(scale.z));
        grabFeedback.localScale = new Vector3(.001f / Mathf.Abs(scale.x), .001f / Mathf.Abs(scale.y), .001f / Mathf.Abs(scale.z));
        grabFeedback.gameObject.AddComponent<Canvas>().renderMode = RenderMode.WorldSpace;

        const float stroke = 3, arm = 25;
        float x = width * .5f + 3;
        float y = height * .5f + 3;
        grabAccents = new UnityEngine.UI.Graphic[9];
        for (int corner = 0; corner < 4; corner++)
        {
            float side = corner % 2 == 0 ? -1 : 1;
            float edge = corner < 2 ? 1 : -1;
            grabAccents[corner * 2] = FeedbackImage("CornerHorizontal", grabFeedback,
                new Vector2(side * (x - (arm - stroke) * .5f), edge * y), new Vector2(arm, stroke));
            grabAccents[corner * 2 + 1] = FeedbackImage("CornerVertical", grabFeedback,
                new Vector2(side * x, edge * (y - arm * .5f)), new Vector2(stroke, arm - stroke));
        }
        grabBadge = FeedbackRect("Badge", grabFeedback, new Vector2(0, height * .5f + 25), new Vector2(176, 36))
            .gameObject.AddComponent<RoundedPanelGraphic>();
        grabBadge.raycastTarget = false;
        var dot = FeedbackRect("StatusDot", grabBadge.transform, new Vector2(-67, 0), new Vector2(9, 9))
            .gameObject.AddComponent<RoundedPanelGraphic>();
        dot.raycastTarget = false;
        grabAccents[8] = dot;
        grabLabel = FeedbackRect("Label", grabBadge.transform, new Vector2(9, 0), new Vector2(144, 36))
            .gameObject.AddComponent<TMPro.TextMeshProUGUI>();
        grabLabel.raycastTarget = false;
        grabLabel.font = ParticipantUIStyle.Font;
        grabLabel.fontSize = 22;
        grabLabel.fontStyle = TMPro.FontStyles.Bold;
        grabLabel.alignment = TMPro.TextAlignmentOptions.Center;
    }

    private static UnityEngine.UI.Image FeedbackImage(string name, Transform parent, Vector2 position, Vector2 size)
    {
        var image = FeedbackRect(name, parent, position, size).gameObject.AddComponent<UnityEngine.UI.Image>();
        image.raycastTarget = false;
        return image;
    }

    private static RectTransform FeedbackRect(string name, Transform parent, Vector2 position, Vector2 size)
    {
        var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = new Vector2(.5f, .5f);
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
        return rect;
    }

    public void SetNormalConfirmationLock(bool locked, TierZone finalZone)
    {
        if (grabInteractable == null || rb == null) return;
        if (locked) ClearHover();
        if (locked != normalConfirmationLocked)
        {
            normalConfirmationLocked = locked;
            if (locked)
            {
                grabWasEnabled = grabInteractable.enabled;
                grabInteractable.enabled = false;
                Debug.Log($"[Normal Card Locked] {gameObject.name}");
            }
            else grabInteractable.enabled = grabWasEnabled;
        }
        if (!locked || finalZone == null) return;
        Transform point = finalZone.GetAvailableSnapPoint(gameObject);
        if (point == null) return;
        if (currentZone == finalZone && CurrentTier == finalZone.tierName && rb.isKinematic &&
            !grabInteractable.isSelected && (transform.position - point.position).sqrMagnitude < 0.000001f &&
            Quaternion.Angle(transform.rotation, point.rotation) < 0.01f) return;
        if (currentZone != null && currentZone != finalZone) currentZone.ReleaseCard(gameObject);
        if (hoveredZone != null) hoveredZone.SetHovered(gameObject, false);
        hoveredZone = null;
        rb.isKinematic = false;
        rb.linearVelocity = Vector3.zero;
        rb.angularVelocity = Vector3.zero;
        rb.position = point.position;
        rb.rotation = point.rotation;
        transform.SetPositionAndRotation(point.position, point.rotation);
        rb.isKinematic = true;
        currentZone = candidateZone = finalZone;
        CurrentTier = finalZone.tierName;
    }

    private Rigidbody rb;
    private XRGrabInteractable grabInteractable;

    private void Awake() 
    {
        if (rb != null) return;
        rb = GetComponent<Rigidbody>();
        cardRenderer = GetComponent<Renderer>();
        grabInteractable = GetComponent<XRGrabInteractable>();

        grabInteractable.selectFilters.Add(this);
        grabInteractable.selectEntered.AddListener(OnGrabbed);
        grabInteractable.selectExited.AddListener(OnReleased);
    }

    private void OnDestroy()
    {
        if (hoveredZone != null) hoveredZone.SetHovered(gameObject, false);
        if (currentZone != null) currentZone.ReleaseCard(gameObject);
        if (grabInteractable == null) return;
        grabInteractable.selectFilters.Remove(this);
        grabInteractable.selectEntered.RemoveListener(OnGrabbed);
        grabInteractable.selectExited.RemoveListener(OnReleased);
    }


    private void OnGrabbed(SelectEnterEventArgs args)
    {
        if (normalPlacementSync != null && normalPlacementSync.RejectLocalInteraction(gameObject.name)) return;
        grabStartPosition = transform.position;
        grabStartRotation = transform.rotation;
        // 再び掴んだ時は動かせるようにする。
        rb.isKinematic = false;
    }

    private void LateUpdate()
    {
        UpdateDragFeedback(grabInteractable != null && grabInteractable.isSelected);
        if (grabState == 0 || grabBadge == null) return;
        var viewer = Camera.main;
        if (viewer != null && viewer.gameObject.scene == gameObject.scene)
            UpdateGrabBadgeSize(viewer.transform.position);
    }

    private void UpdateGrabBadgeSize(Vector3 viewerPosition)
    {
        // Keep the label's angular size roughly steady over the board's working distances.
        const float referenceDistance = .75f;
        const float maxScale = 3.2f;
        float distance = Vector3.Distance(viewerPosition, grabFeedback.position);
        float scale = Mathf.Clamp(distance / referenceDistance, 1f, maxScale);
        var rect = grabBadge.rectTransform;
        rect.localScale = Vector3.one * scale;
        // Keep the lower edge above the card as the badge grows.
        rect.anchoredPosition = new Vector2(0, grabFeedback.rect.height * .5f + 7 + rect.rect.height * .5f * scale);
    }
    private void UpdateDragFeedback(bool held)
    {
        TierZone target = held && CanDrag ? FindDropZone() : null;
        if (target != hoveredZone) { ClearHover(); hoveredZone = target; }
        if (hoveredZone != null) hoveredZone.SetHovered(gameObject, true);
    }
    private void ClearHover()
    {
        if (hoveredZone != null) hoveredZone.SetHovered(gameObject, false);
        hoveredZone = null;
    }
    private void CancelDrag()
    {
        ClearHover();
        if (grabInteractable != null && grabInteractable.isSelected && grabInteractable.interactionManager != null)
            grabInteractable.interactionManager.CancelInteractableSelection((IXRSelectInteractable)grabInteractable);
    }
    private void OnDisable()
    {
        SetGrabFeedback(false, false);
        CancelDrag();
    }
    private void OnApplicationFocus(bool focused) { if (!focused) CancelDrag(); }
    private void OnApplicationPause(bool paused) { if (paused) CancelDrag(); }
    private TierZone FindDropZone()
    {
        if (placementZones == null || placementZones.Length == 0)
        { legacyZone[0] = candidateZone; return CardDropTargetResolver.Resolve(legacyZone, gameObject, transform.position, hoveredZone); }
        return CardDropTargetResolver.Resolve(placementZones, gameObject, transform.position, hoveredZone);
    }

    private void RestorePreviousPlacement()
    {
        Transform point = currentZone != null ? currentZone.GetAvailableSnapPoint(gameObject) : null;
        rb.isKinematic = false;
        rb.linearVelocity = Vector3.zero;
        rb.angularVelocity = Vector3.zero;
        transform.SetPositionAndRotation(point != null ? point.position : grabStartPosition,
            point != null ? point.rotation : grabStartRotation);
        rb.isKinematic = true;
        candidateZone = currentZone;
    }

    private void OnTriggerEnter(Collider other)
    {
        TierZone zone = other.GetComponent<TierZone>();

        if (zone == null)
            return;
        
        candidateZone = zone;

        Debug.Log(
            $"{gameObject.name} -> Tier {zone.tierName} candidate"
        );
    }

    private void OnTriggerExit(Collider other)
    {
        TierZone zone = other.GetComponent<TierZone>();

        if (zone == null)
            return;

        if (candidateZone == zone)
        {
            candidateZone = null;
        }
    }

    private void OnReleased(SelectExitEventArgs args)
    {
        // Preserve the previous target while resolving hysteresis, then clear all presentation.
        TierZone target = CanDrag && !args.isCanceled ? FindDropZone() : null;
        ClearHover();
        if (target == null) { RestorePreviousPlacement(); return; }
        Transform point = target.GetAvailableSnapPoint(gameObject);
        if (point == null) { RestorePreviousPlacement(); return; }
        // Commit through the existing transport before moving; a rejected send must restore the old placement.
        if (!normalPlacementSync.SendPlacement(gameObject.name, target.tierName, true))
        {
            if (currentZone != target) target.ReleaseCard(gameObject);
            RestorePreviousPlacement(); return;
        }
        if (currentZone != null && currentZone != target) currentZone.ReleaseCard(gameObject);
        rb.isKinematic = false; rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero;
        rb.position = point.position; rb.rotation = point.rotation;
        transform.SetPositionAndRotation(point.position, point.rotation); rb.isKinematic = true;
        currentZone = candidateZone = target; CurrentTier = target.tierName;
        Debug.Log($"[Card Drop] {gameObject.name} -> {CurrentTier}", this);
    }

    public void ResetSessionPlacement(TierZone zone)
    {
        // Disabling releases any current XR selection; reset guards suppress its exit send.
        SetNormalConfirmationLock(false, null);
        bool enabled = grabInteractable.enabled;
        grabInteractable.enabled = false;
        if (currentZone != null) currentZone.ReleaseCard(gameObject);
        if (hoveredZone != null) hoveredZone.SetHovered(gameObject, false);
        hoveredZone = null; currentZone = candidateZone = null;
        Transform point = zone.GetAvailableSnapPoint(gameObject);
        if (point == null) { grabInteractable.enabled = enabled; throw new System.InvalidOperationException("Unclassified SnapPoint missing: " + name); }
        rb.isKinematic = false; rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero;
        rb.position = point.position; rb.rotation = point.rotation;
        transform.SetPositionAndRotation(point.position, point.rotation); rb.isKinematic = true;
        currentZone = candidateZone = zone; CurrentTier = zone.tierName;
        grabInteractable.enabled = enabled;
    }

    // Called only by NormalPlacementSync. This never calls OnReleased or sends variables.
    // While held, return false so the synchronizer can retain the latest remote placement.
    public bool ApplySyncedPlacement(TierZone zone)
    {
        if (normalPlacementSync == null || !normalPlacementSync.IsSharedPlacementPhase
            || zone == null || grabInteractable.isSelected)
            return false;

        if (normalPlacementSync.RejectConfirmedPlacement(gameObject.name)) return false;
        Transform snapPoint = zone.GetAvailableSnapPoint(gameObject);
        if (snapPoint == null) return false;

        if (currentZone != null && currentZone != zone)
            currentZone.ReleaseCard(gameObject);

        // Clear both velocities before freezing, including a previously kinematic card.
        rb.isKinematic = false;
        rb.linearVelocity = Vector3.zero;
        rb.angularVelocity = Vector3.zero;
        rb.position = snapPoint.position;
        rb.rotation = snapPoint.rotation;
        transform.SetPositionAndRotation(snapPoint.position, snapPoint.rotation);
        rb.isKinematic = true;

        currentZone = zone;
        candidateZone = zone;
        CurrentTier = zone.tierName;
        Debug.Log($"[Normal Placement Apply] {gameObject.name} -> Tier {CurrentTier}");
        return true;
    }
}
