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
            Lighting.Fog.Color = new Color(17, 24, 36);
            Lighting.Fog.StartDistance = 7f;
            Lighting.Fog.EndDistance = 28f;

            // Cool moonlight leaves room for the flashlight and warm local lights.
            Lighting.AmbientColor = new Vector3(0.055f, 0.075f, 0.115f);
            Lighting.SunColor = new Vector3(0.52f, 0.68f, 1f);
            Lighting.SunIntensity = 0.16f;

            // This light follows the player even when the flashlight is off.
            Lighting.PointIntensity = 0.32f;
            Lighting.PointRange = 3.2f;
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
            settings.BloomThreshold = 0.83f;
            settings.BloomIntensity = 0.55f;
        }


        public void UpdatePointPosition(Vector3 playerPosition) =>
    Lighting.PointPosition = playerPosition + new Vector3(0f, 1.25f, 0f);
    }
}
