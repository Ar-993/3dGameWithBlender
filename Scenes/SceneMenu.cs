using System;
using _3DLight.Gameplay;
using Ars3D.Rendering;
using Gum;
using Gum.DataTypes;
using Gum.Forms;
using Gum.Forms.Controls;
using _3DLight.Gameplay.World;
using Gum.Wireframe;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using BlendState = Microsoft.Xna.Framework.Graphics.BlendState;


namespace _3DLight.Scenes
{
    internal sealed class SceneMenu : IGameScene
    {
        private readonly Game game;
        private readonly SceneManager scenes;
        private readonly Level level = new();
        private readonly SceneLighting lighting = new WorldLighting(LevelSession.ModelName).Lighting;
        private readonly GumService gum = GumService.Default;

        private readonly Vector3 cameraPosition = new(-3f, 4.6f, 17f);
        private readonly Vector3 cameraTarget = new(-3f, 3.8f, 8f);

        private ContentManager? content;
        private SpriteBatch spriteBatch = null!;
        private SceneRenderer sceneRenderer = null!;
        private SpriteFont menuFont = null!;
        private Button playButton = null!;
        private Button exitButton = null!;
        private Matrix view;
        private bool gumStarted;
        private bool disposed;
        private AudioSystem audio;

        public SceneMenu(Game game, SceneManager scenes, AudioSystem audio)
        {
            this.game = game;
            this.scenes = scenes;
            this.audio = audio;
        }

        public void LoadContent()
        {
            content = new ContentManager(
           game.Services,
           game.Content.RootDirectory);

            level.LoadContent(content, LevelSession.ModelName);
            sceneRenderer = new SceneRenderer(game.GraphicsDevice, content);
            sceneRenderer.Snow.Enabled = true; // Включаем снег за кнопками
            sceneRenderer.Snow.Count = 4500; // В меню используем более редкий снег
            menuFont = content.Load<SpriteFont>("Fonts/OldStandardMenu");

            view = Matrix.CreateLookAt(
                cameraPosition,
                cameraTarget,
                Vector3.Up);

            WorldLighting.ConfigureBloom(sceneRenderer.PostProcessing);
            lighting.PointPosition = cameraPosition;

        }
        private void StartGame()
        {
            audio.Play("menu");
            scenes.ChangeScene(() => new GameplayScene(game, audio));
        }

        public void Enter()
        {
            game.IsMouseVisible = true;
            gumStarted = true;
            gum.Initialize(game, DefaultVisualsVersion.V3);
            spriteBatch = new SpriteBatch(game.GraphicsDevice);
            playButton = CreateButton(-150f, (_, _) => StartGame());
            exitButton = CreateButton(-78f, (_, _) => game.Exit());
            AddVolumeSlider("Master", -3, audio.MasterVolume, audio.SetMasterVolume);
            AddVolumeSlider("Music", 67, audio.MusicVolume, audio.SetMusicVolume);
            AddVolumeSlider("Effects", 137, audio.EffectsVolume, audio.SetEffectsVolume);
        }

        private static void AddVolumeSlider(
    string title, float y, float initialVolume, Action<float> setVolume)
        {
            var label = new Label { Text = title };
            label.AddToRoot();
            label.Anchor(Anchor.Center);
            label.Y = y - 26;

            var slider = new Slider
            {
                Minimum = 0,
                Maximum = 100,
                Value = initialVolume * 100,
                Width = 240
            };

            slider.AddToRoot();
            slider.Anchor(Anchor.Center);
            slider.Y = y;

            slider.ValueChanged += (_, _) =>
                setVolume((float)(slider.Value / 100));
        }


        private static Button CreateButton(float offsetY, EventHandler onClick)
        {
            var button = new Button
            {
                Text = string.Empty,
                Width = 240,
                Height = 60,
                WidthUnits = DimensionUnitType.Absolute,
                HeightUnits = DimensionUnitType.Absolute
            };
            button.Visual.AddToRoot();
            button.Anchor(Anchor.Center);
            button.Y = offsetY;
            button.Click += onClick;
            return button;
        }

        public void Update(GameTime gameTime)
        {
            gum.Update(gameTime);
            level.UpdateLamps((float)gameTime.ElapsedGameTime.TotalSeconds);
            audio?.UpdatePositionalSounds(level.LampSounds, cameraPosition, Vector3.Right);
            sceneRenderer.UpdateSnow(gameTime.ElapsedGameTime.TotalSeconds); // Двигаем снег, даже когда камера неподвижна
        }

        public void Draw(GameTime gameTime)
        {
            DrawBackground();
            gum.Draw();
            DrawLabels();
        }

        private void DrawBackground()
        {
            GraphicsDevice graphics = game.GraphicsDevice;

            Matrix projection = Matrix.CreatePerspectiveFieldOfView(
                MathHelper.ToRadians(70f),
                graphics.Viewport.AspectRatio,
                0.04f,
                1000f);

            sceneRenderer.Queue.Clear();
            level.Draw(view, projection, lighting, sceneRenderer.Queue);
            sceneRenderer.Draw(view, projection, lighting);
        }

        private void DrawLabels()
        {
            spriteBatch.Begin(
                SpriteSortMode.Deferred,
                BlendState.AlphaBlend,
                SamplerState.LinearClamp,
                DepthStencilState.None,
                RasterizerState.CullNone);

            DrawButtonText(playButton, "ИГРАТЬ");
            DrawButtonText(exitButton, "ВЫХОД");

            spriteBatch.End();
        }

        private void DrawButtonText(Button button, string text)
        {
            Vector2 size = menuFont.MeasureString(text);

            Vector2 position = new(
                button.AbsoluteLeft + (button.ActualWidth - size.X) / 2f,
                button.AbsoluteTop + (button.ActualHeight - size.Y) / 2f);

            spriteBatch.DrawString(
                menuFont, text,
                position + new Vector2(2f),
                new Color(0, 0, 0, 150));

            spriteBatch.DrawString(
                menuFont, text,
                position,
                new Color(230, 230, 230, 210));

        }

        public void Exit()
        {

        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            audio?.StopPositionalSounds();
            if (gumStarted) gum.Uninitialize();
            spriteBatch?.Dispose();
            sceneRenderer?.Dispose();
            level.Dispose();
            content?.Dispose();
        }
    }
}