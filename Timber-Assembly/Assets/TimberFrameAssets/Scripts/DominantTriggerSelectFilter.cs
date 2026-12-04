using System;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Filtering;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

/// <summary>
/// Restricts selection to the dominant hand's trigger. The default XRI Select action also fires on grip,
/// so this rejects any select that isn't from the dominant interactor while its trigger is held.
/// An optional gate further restricts when the interactable may be selected (e.g. by interaction mode).
/// </summary>
public sealed class DominantTriggerSelectFilter : IXRSelectFilter
{
    private readonly Func<bool> isGateOpen;

    private DominantTriggerSelectFilter(Func<bool> isGateOpen)
    {
        this.isGateOpen = isGateOpen;
    }

    public bool canProcess => true;

    /// <summary>
    /// Makes <paramref name="interactable"/> selectable only with the dominant hand's trigger,
    /// and only while <paramref name="isGateOpen"/> (if given) returns true.
    /// </summary>
    public static void Apply(XRBaseInteractable interactable, Func<bool> isGateOpen = null)
    {
        if (interactable != null)
        {
            interactable.selectFilters.Add(new DominantTriggerSelectFilter(isGateOpen));
        }
    }

    public bool Process(IXRSelectInteractor interactor, IXRSelectInteractable interactable)
    {
        if (!QuestInspectionInput.IsAvailable || !QuestInspectionInput.HasHandedness)
        {
            return false;
        }

        if (isGateOpen != null && !isGateOpen())
        {
            return false;
        }

        InteractorHandedness dominant = QuestInspectionInput.IsLeftHanded
            ? InteractorHandedness.Left : InteractorHandedness.Right;
        return interactor.handedness == dominant && QuestInspectionInput.Trigger.IsPressed();
    }
}
