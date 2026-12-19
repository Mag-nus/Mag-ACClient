using System;

using Silk.NET.Maths;
using Silk.NET.OpenGL;
using Silk.NET.Windowing;

using Mag_ACClient.Rendering;
using Mag_ACClient.Ui;
using Mag_ACClient.World;

namespace Mag_ACClient.Tests
{
    /// <summary>
    /// Draws a frame with the client's real renderer into a window that is never shown, and reads the pixels back.
    /// It needs a display and a graphics driver, so <see cref="TryCreate"/> gives null where there is neither.
    /// An OpenGL context belongs to one thread at a time, and a test moves between threads as it waits, so each call takes the context and lets it go.
    /// </summary>
    internal sealed unsafe class OffscreenRenderer : IDisposable
    {
        private readonly IWindow window;
        private readonly GL gl;
        private readonly GlRenderer renderer;
        private readonly WorldRenderer worldRenderer;

        private OffscreenRenderer(IWindow window)
        {
            this.window = window;
            gl = GL.GetApi(window);
            renderer = new GlRenderer(gl);
            worldRenderer = new WorldRenderer(gl);
            window.GLContext.Clear();
        }

        public static OffscreenRenderer TryCreate()
        {
            try
            {
                var options = WindowOptions.Default;
                options.Size = new Vector2D<int>(64, 64);
                options.IsVisible = false;
                options.API = new GraphicsAPI(ContextAPI.OpenGL, ContextProfile.Core, ContextFlags.ForwardCompatible, new APIVersion(3, 3));

                var window = Window.Create(options);
                window.Initialize();

                return new OffscreenRenderer(window);
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// What the client's window would take the scale of this display to be.
        /// </summary>
        public float PixelsPerUnit => ClientWindow.PixelsPerUnit(window);

        /// <param name="width">In pixels, as is the height.</param>
        /// <param name="scale">How many pixels one of the list's units is.</param>
        /// <param name="world">The world to draw behind the list, as the client's window does, or null for none.</param>
        /// <returns>Four bytes a pixel, row by row from the top.</returns>
        public byte[] Render(DrawList list, int width, int height, float scale = 1, WorldFrame world = null)
        {
            window.GLContext.MakeCurrent();

            var target = gl.GenFramebuffer();
            var texture = gl.GenTexture();
            var depth = gl.GenRenderbuffer();

            gl.BindTexture(TextureTarget.Texture2D, texture);
            gl.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.Rgba8, (uint)width, (uint)height, 0, PixelFormat.Rgba, PixelType.UnsignedByte, null);
            gl.BindFramebuffer(FramebufferTarget.Framebuffer, target);
            gl.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, TextureTarget.Texture2D, texture, 0);
            gl.BindRenderbuffer(RenderbufferTarget.Renderbuffer, depth);
            gl.RenderbufferStorage(RenderbufferTarget.Renderbuffer, InternalFormat.DepthComponent24, (uint)width, (uint)height);
            gl.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthAttachment, RenderbufferTarget.Renderbuffer, depth);

            renderer.Clear(width, height, world != null ? world.Sky : Theme.Background);

            if (world != null)
                worldRenderer.Render(world, width, height);

            renderer.Render(list, width, height, scale);

            var bottomUp = new byte[width * height * 4];
            fixed (byte* pixels = bottomUp)
                gl.ReadPixels(0, 0, (uint)width, (uint)height, PixelFormat.Rgba, PixelType.UnsignedByte, pixels);

            gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
            gl.DeleteFramebuffer(target);
            gl.DeleteTexture(texture);
            gl.DeleteRenderbuffer(depth);
            window.GLContext.Clear();

            // OpenGL's first row is the bottom one.
            var topDown = new byte[bottomUp.Length];
            for (var y = 0; y < height; y++)
                Array.Copy(bottomUp, (height - 1 - y) * width * 4, topDown, y * width * 4, width * 4);

            return topDown;
        }

        public void Dispose()
        {
            window.GLContext.MakeCurrent();
            worldRenderer.Dispose();
            renderer.Dispose();
            window.Dispose();
        }
    }
}
