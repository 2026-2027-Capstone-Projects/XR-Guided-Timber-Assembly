using System;
using UnityEngine;

/// <summary>
/// The layer of the assembly the user is working in: the whole frame, the connections between parts, or individual parts.
/// </summary>
public enum InteractionMode
{
    Structure,
    Connection,
    Part
}

/// <summary>
/// Holds the active <see cref="InteractionMode"/>; changed from the radial menu.
/// </summary>
public static class InteractionModeState
{
    public static InteractionMode Current { get; private set; } = InteractionMode.Structure;

    public static event Action<InteractionMode> Changed;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetSession()
    {
        Current = InteractionMode.Structure;
        Changed = null;
    }

    public static void Set(InteractionMode mode)
    {
        if (mode == Current)
        {
            return;
        }

        Current = mode;
        Changed?.Invoke(mode);
    }
}
