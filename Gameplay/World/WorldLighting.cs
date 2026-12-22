using Ars3D.Rendering;
using Camera;
using Items;
using Microsoft.Xna.Framework;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace _3DLight.Gameplay.World
{
    internal class WorldLighting
    {
        private bool flashlightOn = true;
        public SceneLighting Lighting { get; } = new();

        public WorldLighting(string levelName)
        {
            Lighting.Fog.Enabled = LevelSession.ModelName == "gas_station";
            Lighting.Fog.Color = new Color(21, 31, 48);
            Lighting.Fog.StartDistance = 8f;
            Lighting.Fog.EndDistance = 40f;

            // Cool moonlight leaves room for the flashlight and warm local lights.
            Lighting.AmbientColor = new Vector3(0.07f, 0.095f, 0.15f);
            Lighting.SunColor = new Vector3(0.52f, 0.68f, 1f);
            Lighting.SunIntensity = 0.24f;

            // This light follows the player even when the flashlight is off.
            Lighting.PointIntensity = 0.32f;
            Lighting.PointRange = 3.2f;

            // Wide soft pools of cold light under the canopy.
            Lighting.LampColor = new Vector3(0.55f, 0.86f, 1f);
            Lighting.LampIntensity = 4f;
            Lighting.LampRange = 14f;
            Lighting.LampInnerAngle = 18f;
            Lighting.LampOuterAngle = 38f;
        }

        public void UpdateFlashlight(bool togglePressed, ItemInteraction items, FirstPersonCamera camera, bool playerIsDead)
        {   
            if (togglePressed && items.HeldItem?.State.Definition.Id == "flashlight")
                flashlightOn = !flashlightOn;

            bool holdingFlashlight = items.TryGetHeldLight(camera.Position, camera.Forward,
                out Vector3 lightOrigin, out Vector3 lightDirection);
            Lighting.FlashlightEnabled = flashlightOn && holdingFlashlight && !playerIsDead;
            Lighting.FlashlightPosition = lightOrigin;
            Lighting.FlashlightDirection = lightDirection;
        }

        public static void ConfigureBloom(PostProcessSettings settings)
        {
            settings.BloomThreshold = 0.62f;
            settings.BloomIntensity = 0.9f;
            settings.Exposure = 1.08f;
            settings.Saturation = 1.08f;
            settings.VignetteStrength = 0.3f;
        }


        public void UpdatePointPosition(Vector3 playerPosition) =>
    Lighting.PointPosition = playerPosition + new Vector3(0f, 1.25f, 0f);
    }
}
