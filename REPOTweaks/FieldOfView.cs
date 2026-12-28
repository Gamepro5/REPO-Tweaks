using HarmonyLib;
using UnityEngine;

namespace REPOTweaks
{
    /// <summary>
    /// The player's own field of view. The game still works out its zooms
    /// (sprinting, tumbling, enemy scares) around its normal view; the result is
    /// then widened, so every zoom keeps the strength it has in the vanilla game.
    /// </summary>
    internal static class FieldOfView
    {
        /// <summary>1 while the map is held up, 0 when it is away, smoothed in between.</summary>
        private static float mapBlend;

        private static bool IsVanilla(CameraZoom zoom) =>
            Mathf.Approximately(Cfg.FieldOfView.Value, zoom.playerZoomDefault);

        /// <summary>Widens a view by the ratio between the chosen view and the vanilla one.</summary>
        private static float Widen(CameraZoom zoom, float view)
        {
            float widened = 2f * Mathf.Rad2Deg * Mathf.Atan(HalfTan(view) * HalfTan(Cfg.FieldOfView.Value) / HalfTan(zoom.playerZoomDefault));
            // The map is held in front of the camera, so it keeps its vanilla view to stay readable.
            return Mathf.Clamp(Mathf.Lerp(widened, view, Mathf.SmoothStep(0f, 1f, mapBlend)), zoom.MinimumZoom, zoom.MaximumZoom);
        }

        private static float HalfTan(float degrees) => Mathf.Tan(Mathf.Clamp(degrees, 1f, 170f) * 0.5f * Mathf.Deg2Rad);

        [HarmonyPatch(typeof(CameraZoom), "Update")]
        private static class ZoomPatch
        {
            [HarmonyPostfix]
            private static void Postfix(CameraZoom __instance)
            {
                // Other cameras use this class too; only the player's has a controller.
                // Before the level is ready the game leaves the zoom alone, and so must this.
                if (!__instance.PlayerController || !LevelGenerator.Instance || !LevelGenerator.Instance.Generated)
                {
                    return;
                }

                bool mapOpen = __instance.OverrideActive && __instance.OverrideZoomObject && MapToolController.instance &&
                    __instance.OverrideZoomObject == MapToolController.instance.gameObject;
                mapBlend = Mathf.MoveTowards(mapBlend, mapOpen ? 1f : 0f, 2f * Time.deltaTime);

                // Menu levels are framed by their own camera.
                if (IsVanilla(__instance) || (SemiFunc.MenuLevel() && CameraNoPlayerTarget.instance))
                {
                    return;
                }

                float vanilla = __instance.zoomFinal;
                __instance.zoomFinal = Widen(__instance, vanilla);

                // Tell the game's culling how far to the sides the player can now see.
                float widest = Mathf.Max(vanilla, Mathf.Max(__instance.zoomCurrent, __instance.zoomNew) +
                    __instance.SprintZoomCurrent + __instance.TumbleVelocityZoom);
                SemiFunc.PlayerCameraVisibilityOverride(Widen(__instance, widest));

                if (SpectateCamera.instance)
                {
                    return;
                }
                foreach (Camera cam in __instance.cams)
                {
                    cam.fieldOfView = __instance.zoomFinal;
                }
            }
        }

        /// <summary>Watching a teammate uses the chosen view as well.</summary>
        [HarmonyPatch(typeof(SpectateCamera), "StateNormal")]
        private static class SpectatePatch
        {
            [HarmonyPostfix]
            private static void Postfix(SpectateCamera __instance)
            {
                if (!__instance.player || !CameraZoom.Instance)
                {
                    return;
                }
                __instance.MainCamera.fieldOfView = Cfg.FieldOfView.Value;
                __instance.TopCamera.fieldOfView = Cfg.FieldOfView.Value;
            }
        }

        /// <summary>
        /// The glitch effect is a picture in front of the camera that the game
        /// scales by the plain ratio of angles, which leaves gaps at the edges of
        /// a wide view.
        /// </summary>
        [HarmonyPatch(typeof(CameraGlitch), "Update")]
        private static class GlitchPatch
        {
            [HarmonyPostfix]
            private static void Postfix(CameraGlitch __instance)
            {
                if (!CameraZoom.Instance || IsVanilla(CameraZoom.Instance) || !__instance.targetCamera)
                {
                    return;
                }
                float scale = HalfTan(__instance.targetCamera.fieldOfView) / HalfTan(__instance.targetCameraFOV);
                __instance.transform.localScale = new Vector3(scale, scale, scale);
            }
        }
    }
}
