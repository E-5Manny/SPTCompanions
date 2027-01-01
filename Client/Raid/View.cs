using System;
using EFT;
using EFT.CameraControl;
using UnityEngine;

namespace SPTCompanions.Client.Raid;

/// <summary>
/// The line the player points along: through the middle of the picture they see. In first person that is the game's own
/// interaction ray. A third person camera stands behind and beside them, and the ray Third Person Overhaul gives for
/// reaching at things is only right as far as an arm reaches: it runs from the head to what the crosshair covers about
/// 5 m out, so at 50 m it is metres to the side (2027-01-01: watch orders beside the spot, marks that found nobody).
/// </summary>
internal static class View
{
    // A camera this far from the player's eyes isn't theirs
    private const float Apart = 0.25f;

    private static readonly Camera.CameraCallback Drawn = (Action<Camera>)BeforeDrawing;
    private static bool _on;
    private static Vector3 _from;
    private static Quaternion _look = Quaternion.identity;
    private static int _frame = -100;

    internal static void Start()
    {
        if (!_on)
        {
            _on = true;
            Camera.onPreCull += Drawn;
        }
    }

    internal static void Stop()
    {
        if (_on)
        {
            _on = false;
            Camera.onPreCull -= Drawn;
        }

        _frame = -100;
    }

    // As it is drawn: any mod with a camera of its own has placed it by then
    private static void BeforeDrawing(Camera camera)
    {
        if (camera == CameraManager.Instance?.Camera)
        {
            var at = camera.transform;
            _from = at.position;
            _look = at.rotation;
            _frame = Time.frameCount;
        }
    }

    /// <summary>The picture is drawn from somewhere other than the player's eyes.</summary>
    internal static bool ThirdPerson(Player main) =>
        Time.frameCount - _frame <= 2 && main.CameraPosition != null
        && Vector3.Distance(_from, main.CameraPosition.position) is > Apart and < 8f;

    internal static Ray Aim(Player main) =>
        ThirdPerson(main) ? new Ray(_from, _look * Vector3.forward) : main.InteractionRay;
}
