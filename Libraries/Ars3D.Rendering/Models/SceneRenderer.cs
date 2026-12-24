using Ars3D.Rendering.Weather;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;

namespace Ars3D.Rendering;

/// <summary>Owns the frame targets and executes geometry, fog, transparency and post passes.</summary>
public sealed class SceneRenderer : IDisposable
{
    private readonly GraphicsDevice graphicsDevice;
    private readonly Effect depthEffect;
    private readonly Effect fogEffect;
    private readonly Effect postEffect;
    private readonly SmokeRenderer smoke; // Отдельный проход для дыма
    private readonly SnowRenderer snow; // Отдельный проход для осадков
    public SnowSettings Snow => snow.Settings; // Через это свойство сцена управляет снегом
    public void UpdateSnow(double seconds) => snow.Update(seconds); // Передаём секунды симуляции
    private readonly SpriteBatch spriteBatch;
    private readonly BlendState fogBlend = new()
    {
        ColorSourceBlend = Blend.SourceAlpha,
        ColorDestinationBlend = Blend.InverseSourceAlpha,
        AlphaSourceBlend = Blend.Zero,
        AlphaDestinationBlend = Blend.One
    };
    private RenderTarget2D depthTarget = null!;
    private RenderTarget2D sceneTarget = null!;
    private RenderTarget2D bloom = null!;
    private RenderTarget2D scratch = null!;
    private int requestedSamples = -1;
    private bool disposed;

    public SceneRenderQueue Queue { get; }
    public PostProcessSettings PostProcessing { get; } = new();
    public List<SmokeEmitter> Smoke => smoke.Emitters; // Через это свойство сцена управляет дымом>
    public void UpdateSmoke(double seconds) => smoke.Update(seconds); // Передаём секунды симуляции
    public SceneRenderer(GraphicsDevice graphicsDevice, ContentManager content)
    {
        this.graphicsDevice = graphicsDevice;
        // Effects belong to the caller's ContentManager, unlike our targets and SpriteBatch.
        depthEffect = content.Load<Effect>("DepthShader");
        fogEffect = content.Load<Effect>("FogShader");
        postEffect = content.Load<Effect>("PostProcess");
        smoke = new SmokeRenderer(content.Load<Effect>("SmokeShader")); // Ресурс из шага 3, без расширения
        snow = new SnowRenderer(content.Load<Effect>("SnowShader")); // Ресурс из шага 3, без расширения
        Queue = new SceneRenderQueue(graphicsDevice);
        spriteBatch = new SpriteBatch(graphicsDevice);
        try
        {
            EnsureTargets(fogEnabled: true);
        }
        catch
        {
            spriteBatch.Dispose();
            fogBlend.Dispose();
            throw;
        }
    }

    /// <summary>Draws queued objects to the back buffer. Draw the HUD after this returns.</summary>
    public void Draw(Matrix view, Matrix projection, SceneLighting lighting)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        ArgumentNullException.ThrowIfNull(lighting);
        if (graphicsDevice.GetRenderTargets().Length != 0)
            throw new InvalidOperationException("SceneRenderer.Draw must start on the back buffer.");

        EnsureTargets(lighting.Fog.Enabled);
        graphicsDevice.Textures[0] = null;
        try
        {
            // The distance texture is sampled by fog. Its hardware depth buffer only
            // chooses the nearest opaque surface; it is not itself sampled as a texture.
            if (lighting.Fog.Enabled)
            {
                graphicsDevice.SetRenderTarget(depthTarget);
                graphicsDevice.Clear(ClearOptions.Target | ClearOptions.DepthBuffer,
                    Color.White, 1f, 0);
                Queue.DrawDepth(view, projection, lighting, depthEffect,
                    lighting.Fog.EffectiveEndDistance);
            }

            graphicsDevice.SetRenderTarget(sceneTarget);
            graphicsDevice.Clear(ClearOptions.Target | ClearOptions.DepthBuffer,
                lighting.Fog.Enabled ? lighting.Fog.Color : new Color(25, 30, 40), 1f, 0);
            Queue.DrawOpaque(view, projection, lighting);

            if (lighting.Fog.Enabled)
            {
                lighting.Fog.Apply(fogEffect.Parameters);
                fogEffect.Parameters["DepthFar"].SetValue(lighting.Fog.EffectiveEndDistance);
                // Fog emits (fogColor, fogAmount) and alpha blends over sceneTarget.
                // It reads only depthTarget, so sceneTarget can remain bound throughout
                // opaque -> fog -> transparent, preserving the opaque depth buffer.
                DrawFullscreen(depthTarget, fogEffect, fogBlend,
                    SamplerState.PointClamp);
            }

            snow.Draw(view, projection, lighting); // Пишем в sceneTarget, пока есть глубина непрозрачных объектов
            smoke.Draw(view, projection, lighting); // Пишем в sceneTarget, пока есть глубина непрозрачных объектов
            Queue.DrawTransparent(view, projection, lighting);

            // Never sample the target currently being written. Further image effects
            // can alternate sceneTarget and postTarget before the final presentation.
            PostProcessing.Apply(postEffect, (float)sceneTarget.Width / sceneTarget.Height);
            bool enabled = float.IsFinite(PostProcessing.BloomIntensity) && PostProcessing.BloomIntensity > 0;
            if (enabled)
            {
                postEffect.CurrentTechnique = postEffect.Techniques["BloomExtract"];
                DrawBloomPass(sceneTarget, bloom);

                postEffect.CurrentTechnique = postEffect.Techniques["BloomBlur"];
                var step = postEffect.Parameters["BlurStep"];
                step.SetValue(new Vector2(1f / bloom.Width, 0));
                DrawBloomPass(bloom, scratch);
                step.SetValue(new Vector2(0, 1f / bloom.Height));
                DrawBloomPass(scratch, bloom);
            }

            graphicsDevice.Textures[0] = null;
            graphicsDevice.SetRenderTarget(null);
            postEffect.CurrentTechnique = postEffect.Techniques["PostProcessTechnique"];
            postEffect.Parameters["BloomTexture"].SetValue(enabled ? bloom : sceneTarget);
            DrawFullscreen(sceneTarget, postEffect, BlendState.Opaque, SamplerState.LinearClamp);
        }
        finally
        {
            graphicsDevice.Textures[0] = null;
            graphicsDevice.Textures[1] = null;
            graphicsDevice.SetRenderTarget(null);
        }
    }

    private void DrawBloomPass(Texture2D source, RenderTarget2D destination)
    {
        graphicsDevice.Textures[0] = null;
        graphicsDevice.Textures[1] = null;
        graphicsDevice.SetRenderTarget(destination);
        DrawFullscreen(source, postEffect, BlendState.Opaque, SamplerState.LinearClamp);
    }

    private void DrawFullscreen(Texture2D source, Effect? effect, BlendState blend,
        SamplerState sampler)
    {
        spriteBatch.Begin(SpriteSortMode.Deferred, blend, sampler,
            DepthStencilState.None, RasterizerState.CullNone, effect);
        spriteBatch.Draw(source, graphicsDevice.Viewport.Bounds, Color.White);
        spriteBatch.End();
    }

    private void EnsureTargets(bool fogEnabled)
    {
        // Read the back-buffer viewport, never the size of one of our intermediate targets.
        int width = Math.Max(1, graphicsDevice.Viewport.Width);
        int height = Math.Max(1, graphicsDevice.Viewport.Height);
        // Packed single-sample distance and opaque color must describe the same
        // coverage. MSAA color with single-sample depth would erase silhouette edges
        // in the fog overlay. Keep hardware MSAA for frames that do not need fog.
        int samples = fogEnabled ? 0 : graphicsDevice.PresentationParameters.MultiSampleCount;
        if (sceneTarget is not null && !sceneTarget.IsDisposed &&
            sceneTarget.Width == width && sceneTarget.Height == height &&
            requestedSamples == samples)
            return;

        RenderTarget2D? newDepth = null;
        RenderTarget2D? newScene = null;
        RenderTarget2D? newBloom = null;
        RenderTarget2D? newScratch = null;
        try
        {
            // Packed distances must not be averaged by MSAA resolves or linear filtering.
            newDepth = new RenderTarget2D(graphicsDevice, width, height, false,
                SurfaceFormat.Color, DepthFormat.Depth24);
            newScene = new RenderTarget2D(graphicsDevice, width, height, false,
                SurfaceFormat.Color, DepthFormat.Depth24, samples, RenderTargetUsage.DiscardContents);
            int w = Math.Max(1, width / 4);
            int h = Math.Max(1, height / 4);
            newBloom = new RenderTarget2D(graphicsDevice, w, h, false, SurfaceFormat.Color, DepthFormat.None);
            newScratch = new RenderTarget2D(graphicsDevice, w, h, false,
                SurfaceFormat.Color, DepthFormat.None);
        }
        catch
        {
            newBloom?.Dispose();
            newScratch?.Dispose();
            newScene?.Dispose();
            newDepth?.Dispose();
            throw;
        }

        graphicsDevice.Textures[0] = null;
        depthTarget?.Dispose();
        sceneTarget?.Dispose();
        bloom?.Dispose();
        scratch?.Dispose();
        depthTarget = newDepth;
        sceneTarget = newScene;
        bloom = newBloom;
        scratch = newScratch;
        requestedSamples = samples;
    }

    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        Queue.Clear();
        depthTarget.Dispose();
        sceneTarget.Dispose();
        bloom.Dispose();
        scratch.Dispose();
        spriteBatch.Dispose();
        fogBlend.Dispose();
    }
}