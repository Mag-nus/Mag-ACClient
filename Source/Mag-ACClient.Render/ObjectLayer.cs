using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Silk.NET.OpenGL;

using ACE.Entity.Enum;
using Mag_ACClient.Assets;

namespace Mag_ACClient.Render
{
    /// <summary>
    /// Draws the static objects of the landblocks (placed objects and buildings): one vertex buffer per surface and landblock, lit per vertex like the ground
    /// and fogged the same way, opaque surfaces first and then the translucent ones.
    /// </summary>
    public sealed unsafe class ObjectLayer : IDisposable
    {
        private const string VertexShader = @"#version 330 core
layout(location = 0) in vec3 aPosition;
layout(location = 1) in vec3 aNormal;
layout(location = 2) in vec2 aUv;
uniform mat4 uViewProj;
uniform mat4 uModel;
uniform vec3 uEye;
uniform vec3 uSunVector;
uniform vec3 uSunColor;
uniform vec3 uAmbient;
uniform vec2 uFogRange;
uniform vec2 uUvOffset;
uniform bool uUseSun;
uniform int uLightCount;
uniform vec3 uLightPos[32];
uniform vec3 uLightColor[32];
uniform float uLightIntensity[32];
uniform float uLightFalloff[32];
out float vFog;
out vec3 vSun;
out vec3 vEmissiveLight;
out vec3 vAmbient;
out vec2 vUv;
void main()
{
    vec3 world = (uModel * vec4(aPosition, 1.0)).xyz;
    vec3 normal = normalize(mat3(uModel) * aNormal);
    vSun = uUseSun ? uSunColor * max(dot(normal, uSunVector), 0.0) : vec3(0.0);
    // Retail calc_point_light for EnvCells: range = falloff * 1.3, wrapped normal (N.L + 0.5) / 1.5, 1/d^2 past 1 m, per-channel cap at light color, applied as emissive.
    vEmissiveLight = vec3(0.0);
    for (int i = 0; i < uLightCount; i++)
    {
        vec3 delta = uLightPos[i] - world;
        float dist = length(delta);
        float range = uLightFalloff[i] * 1.3;
        if (dist < range)
        {
            float ndotl = dist > 0.001 ? dot(normal, delta / dist) : 1.0;
            float wrap = (ndotl + 0.5) / 1.5;
            if (wrap > 0.0)
            {
                float invD2 = dist > 1.0 ? 1.0 / (dist * dist) : 1.0;
                float s = (1.0 - dist / range) * uLightIntensity[i] * wrap * invD2;
                vEmissiveLight += min(uLightColor[i] * s, uLightColor[i]);
            }
        }
    }
    vAmbient = uAmbient;
    vFog = uFogRange.y > 0.0 ? clamp((uFogRange.y - length(world - uEye)) / (uFogRange.y - uFogRange.x), 0.0, 1.0) : 1.0;
    vUv = aUv + uUvOffset;
    gl_Position = uViewProj * vec4(world, 1.0);
}";

        private const string FragmentShader = @"#version 330 core
in float vFog;
in vec3 vSun;
in vec3 vEmissiveLight;
in vec3 vAmbient;
in vec2 vUv;
uniform sampler2D uTexture;
uniform vec3 uFogColor;
uniform float uAlpha;
uniform bool uClip;
uniform float uAlphaTestRef;
uniform bool uLuminous;
uniform bool uBlackKey;
uniform bool uFogEnabled;
uniform float uEmissive;
uniform float uDiffuse;
out vec4 oColor;
void main()
{
    vec4 texel = texture(uTexture, vUv);
    if (uBlackKey)
        texel.a = max(texel.r, max(texel.g, texel.b));
    if (uClip && texel.a < uAlphaTestRef)
        discard;
    // The fixed-function material (ambient 1): emissive + point-light emissive + ambient + diffuse * sun.
    vec3 light = uLuminous ? vec3(1.0) : clamp(vec3(uEmissive) + vEmissiveLight + vAmbient + uDiffuse * vSun, 0.0, 1.0);
    vec3 color = uFogEnabled ? mix(uFogColor, texel.rgb * light, vFog) : texel.rgb * light;
    oColor = vec4(color, uAlpha * texel.a);
}";

        private sealed class Draw
        {
            public uint Vao;
            public uint Vbo;
            public int Count;
            public ObjectSurface Surface;
            public uint Texture;
            public SkyPiece Piece;
            public bool Indoor;
        }

        private readonly GL gl;
        private readonly bool trilinear;
        private readonly uint program;
        private readonly List<Draw> draws = new List<Draw>();
        private readonly List<Draw> skyDraws = new List<Draw>();
        private readonly Dictionary<ObjectSurface, uint> textures = new Dictionary<ObjectSurface, uint>();
        private readonly Dictionary<uint, Vector2> texTotals = new Dictionary<uint, Vector2>();
        private readonly Dictionary<uint, Vector2> texVelocities = new Dictionary<uint, Vector2>();
        private readonly List<PointLight> pointLights = new List<PointLight>();

        public void SetPointLights(IEnumerable<PointLight> lights)
        {
            pointLights.Clear();
            pointLights.AddRange(lights);
        }

        public int DrawCount => draws.Count;
        public int TextureCount => textures.Count;

        public ObjectLayer(GL gl, bool trilinear)
        {
            this.gl = gl;
            this.trilinear = trilinear;
            var vertex = Compile(ShaderType.VertexShader, VertexShader);
            var fragment = Compile(ShaderType.FragmentShader, FragmentShader);
            program = gl.CreateProgram();
            gl.AttachShader(program, vertex);
            gl.AttachShader(program, fragment);
            gl.LinkProgram(program);
            gl.GetProgram(program, ProgramPropertyARB.LinkStatus, out var linked);
            if (linked == 0)
                throw new InvalidOperationException("Object shader link failed: " + gl.GetProgramInfoLog(program));

            gl.DeleteShader(vertex);
            gl.DeleteShader(fragment);
        }

        public void Add(ObjectDraw draw) => Add(draw, null);

        /// <summary>
        /// A model of the sky: drawn around the camera, turned by the piece's rotation, self-lit and without fog.
        /// </summary>
        public void AddSky(ObjectDraw draw, SkyPiece piece) => Add(draw, piece);

        private void Add(ObjectDraw draw, SkyPiece piece)
        {
            if (draw.VertexCount == 0)
                return;

            var vao = gl.GenVertexArray();
            var vbo = gl.GenBuffer();
            gl.BindVertexArray(vao);
            gl.BindBuffer(BufferTargetARB.ArrayBuffer, vbo);
            fixed (float* p = draw.Vertices)
                gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(draw.Vertices.Length * sizeof(float)), p, BufferUsageARB.StaticDraw);

            var stride = (uint)(ObjectDraw.FloatsPerVertex * sizeof(float));
            Attribute(0, 3, 0, stride);
            Attribute(1, 3, 3, stride);
            Attribute(2, 2, 6, stride);

            if (!textures.TryGetValue(draw.Surface, out var texture))
                textures[draw.Surface] = texture = Upload(draw.Surface);

            (piece == null ? draws : skyDraws).Add(new Draw { Vao = vao, Vbo = vbo, Count = draw.VertexCount, Surface = draw.Surface, Texture = texture, Piece = piece, Indoor = draw.Indoor });
            if (piece != null && piece.TexVelocity != Vector2.Zero)
            {
                texTotals.TryAdd(piece.ModelId, Vector2.Zero);
                texVelocities[piece.ModelId] = piece.TexVelocity;
            }
        }

        /// <summary>
        /// Advances per-model sky texture UV scrolling using retail's wrap rule (subtract 1.0 from the step once total >= 1.0).
        /// </summary>
        public void Update(float deltaTime)
        {
            foreach (var (modelId, velocity) in texVelocities)
            {
                var total = texTotals[modelId];
                var du = deltaTime * velocity.X;
                var dv = deltaTime * velocity.Y;
                if (total.X >= 1f)
                    du -= 1f;
                if (total.Y >= 1f)
                    dv -= 1f;
                texTotals[modelId] = new Vector2(total.X + du, total.Y + dv);
            }
        }

        /// <summary>
        /// The sky objects drawn either before (<paramref name="after"/> = false) or after (<paramref name="after"/> = true) the landscape, without depth.
        /// </summary>
        public void RenderSky(Matrix4x4 viewProjection, Vector3 eye, SkyState sky, bool after)
        {
            if (skyDraws.Count == 0)
                return;

            Begin(viewProjection, eye, sky, true);
            gl.Disable(EnableCap.DepthTest);
            gl.Disable(EnableCap.CullFace);
            gl.Enable(EnableCap.Blend);
            DrawList(skyDraws, null, after);
            gl.Disable(EnableCap.Blend);
            gl.Enable(EnableCap.DepthTest);
        }

        public void Render(Matrix4x4 viewProjection, Vector3 eye, SkyState sky, bool indoorOnly = false)
        {
            if (draws.Count == 0)
                return;

            Begin(viewProjection, eye, sky, false, indoorOnly);
            gl.Enable(EnableCap.CullFace);
            gl.CullFace(TriangleFace.Back);
            DrawList(draws, false, null);

            gl.Enable(EnableCap.Blend);
            gl.DepthMask(false);
            DrawList(draws, true, null);
            gl.DepthMask(true);
            gl.Disable(EnableCap.Blend);
            gl.Disable(EnableCap.CullFace);
        }

        private void Begin(Matrix4x4 viewProjection, Vector3 eye, SkyState sky, bool skyPass, bool indoorOnly = false)
        {
            var ambient = indoorOnly ? new Vector3(0.2f) : sky.AmbientColor * (sky.AmbientLevel + sky.SunVector.Length() * 0.2f);
            gl.UseProgram(program);
            gl.UniformMatrix4(Location("uViewProj"), 1, false, (float*)&viewProjection);
            gl.Uniform3(Location("uEye"), eye.X, eye.Y, eye.Z);
            gl.Uniform3(Location("uSunVector"), indoorOnly ? 0f : sky.SunVector.X, indoorOnly ? 0f : sky.SunVector.Y, indoorOnly ? 0f : sky.SunVector.Z);
            gl.Uniform3(Location("uSunColor"), sky.SunColor.X, sky.SunColor.Y, sky.SunColor.Z);
            gl.Uniform3(Location("uAmbient"), ambient.X, ambient.Y, ambient.Z);
            gl.Uniform2(Location("uFogRange"), sky.FogStart, skyPass ? 0f : sky.FogEnd);
            gl.Uniform3(Location("uFogColor"), sky.FogColor.X, sky.FogColor.Y, sky.FogColor.Z);
            gl.Uniform1(Location("uTexture"), 0);
            gl.ActiveTexture(TextureUnit.Texture0);
            skyMode = skyPass;
            var identity = Matrix4x4.Identity;
            gl.UniformMatrix4(Location("uModel"), 1, false, (float*)&identity);
            gl.Uniform2(Location("uUvOffset"), 0f, 0f);
            activeLightCount = 0;
            if (!skyPass)
            {
                var lights = new List<PointLight>();
                if (indoorOnly)
                    lights.Add(new PointLight { Position = eye + new Vector3(0f, 0f, 2f), Color = Vector3.One, Intensity = 2.25f, Falloff = 10f });
                lights.AddRange(pointLights.OrderBy(l => Vector3.DistanceSquared(l.Position, eye)).Take(32 - lights.Count));
                activeLightCount = lights.Count;
                for (var i = 0; i < lights.Count; i++)
                {
                    gl.Uniform3(Location($"uLightPos[{i}]"), lights[i].Position.X, lights[i].Position.Y, lights[i].Position.Z);
                    gl.Uniform3(Location($"uLightColor[{i}]"), lights[i].Color.X, lights[i].Color.Y, lights[i].Color.Z);
                    gl.Uniform1(Location($"uLightIntensity[{i}]"), lights[i].Intensity);
                    gl.Uniform1(Location($"uLightFalloff[{i}]"), lights[i].Falloff);
                }
            }
            this.eye = eye;
        }

        private bool skyMode;
        private int activeLightCount;
        private Vector3 eye;

        // translucent: null draws everything (sky pass), false the depth-writing surfaces, true the translucent ones.
        private void DrawList(List<Draw> list, bool? translucent, bool? skyAfter)
        {
            foreach (var draw in list)
            {
                var surface = draw.Surface;
                var piece = draw.Piece;
                if (skyAfter != null && piece != null && piece.After != skyAfter.Value)
                    continue;
                var flags = surface.Flags;
                var alpha = surface.Alpha;
                var materialAlpha = piece != null && piece.Transparent >= 0f;
                if (materialAlpha)
                    alpha *= 1f - piece.Transparent * 0.01f;

                // Blend factors and alpha test follow D3DPolyRender::SetSurface (0x59d520) in order.
                var hasAdditive = flags.HasFlag(SurfaceType.Additive);
                BlendingFactor src, dst;
                bool blend;
                var alphaTest = false;
                if (flags.HasFlag(SurfaceType.Alpha))
                {
                    src = BlendingFactor.SrcAlpha;
                    dst = hasAdditive ? BlendingFactor.One : BlendingFactor.OneMinusSrcAlpha;
                    blend = true;
                }
                else if (flags.HasFlag(SurfaceType.InvAlpha))
                {
                    src = BlendingFactor.OneMinusSrcAlpha;
                    dst = hasAdditive ? BlendingFactor.One : BlendingFactor.SrcAlpha;
                    blend = true;
                }
                else if (hasAdditive)
                {
                    src = BlendingFactor.One;
                    dst = BlendingFactor.One;
                    blend = true;
                }
                else
                {
                    src = BlendingFactor.One;
                    dst = BlendingFactor.Zero;
                    blend = false;
                }

                if (flags.HasFlag(SurfaceType.Base1ClipMap))
                {
                    if (!blend)
                    {
                        src = BlendingFactor.SrcAlpha;
                        dst = BlendingFactor.OneMinusSrcAlpha;
                    }
                    blend = true;
                    alphaTest = true;
                }

                if (flags.HasFlag(SurfaceType.Translucent) && (!blend || alphaTest))
                {
                    src = BlendingFactor.SrcAlpha;
                    dst = BlendingFactor.OneMinusSrcAlpha;
                    blend = true;
                    alphaTest = false;
                }

                if (materialAlpha && (!blend || alphaTest))
                {
                    src = BlendingFactor.SrcAlpha;
                    dst = BlendingFactor.OneMinusSrcAlpha;
                    blend = true;
                    alphaTest = false;
                }

                var depthWrite = alphaTest || !blend;
                if (translucent != null && depthWrite == translucent.Value)
                    continue;

                if (blend)
                {
                    gl.Enable(EnableCap.Blend);
                    gl.BlendFunc(src, dst);
                }
                else
                    gl.Disable(EnableCap.Blend);

                if (piece != null)
                {
                    var origin = piece.DropWeather ? new Vector3(eye.X, eye.Y, eye.Z - 120f) : eye;
                    var model = Matrix4x4.CreateFromQuaternion(piece.Rotation) * Matrix4x4.CreateTranslation(origin);
                    gl.UniformMatrix4(Location("uModel"), 1, false, (float*)&model);
                    var uvOffset = piece.TexVelocity != Vector2.Zero && texTotals.TryGetValue(piece.ModelId, out var t) ? t : Vector2.Zero;
                    gl.Uniform2(Location("uUvOffset"), uvOffset.X, uvOffset.Y);
                }

                gl.Uniform1(Location("uUseSun"), draw.Indoor ? 0 : 1);
                gl.Uniform1(Location("uLightCount"), draw.Indoor ? activeLightCount : 0);
                gl.Uniform1(Location("uBlackKey"), surface.BlackKey ? 1 : 0);
                gl.Uniform1(Location("uAlpha"), alpha);
                gl.Uniform1(Location("uClip"), alphaTest ? 1 : 0);
                gl.Uniform1(Location("uAlphaTestRef"), surface.Paletted ? 100f / 255f : 200f / 255f);
                gl.Uniform1(Location("uFogEnabled"), !skyMode && !hasAdditive ? 1 : 0);
                gl.Uniform1(Location("uLuminous"), flags.HasFlag(SurfaceType.Luminous) ? 1 : 0);
                gl.Uniform1(Location("uEmissive"), piece != null && piece.Luminosity > 0f ? piece.Luminosity * 0.01f : surface.Emissive);
                gl.Uniform1(Location("uDiffuse"), piece != null && piece.MaxBright > 0f ? piece.MaxBright * 0.01f : surface.Diffuse);
                gl.BindTexture(TextureTarget.Texture2D, draw.Texture);
                var wrap = piece != null && piece.TexVelocity == Vector2.Zero ? TextureWrapMode.ClampToEdge : TextureWrapMode.Repeat;
                gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)wrap);
                gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)wrap);
                gl.BindVertexArray(draw.Vao);
                gl.DrawArrays(PrimitiveType.Triangles, 0, (uint)draw.Count);
            }
        }

        private readonly Dictionary<string, int> locations = new Dictionary<string, int>();

        private int Location(string name)
        {
            if (!locations.TryGetValue(name, out var location))
                locations[name] = location = gl.GetUniformLocation(program, name);
            return location;
        }

        private uint Upload(ObjectSurface surface)
        {
            var id = gl.GenTexture();
            gl.BindTexture(TextureTarget.Texture2D, id);
            fixed (byte* p = surface.Rgba)
                gl.TexImage2D(TextureTarget.Texture2D, 0, (int)InternalFormat.Rgba8, (uint)surface.Width, (uint)surface.Height, 0, PixelFormat.Rgba, PixelType.UnsignedByte, p);

            gl.GenerateMipmap(TextureTarget.Texture2D);
            gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)(trilinear ? TextureMinFilter.LinearMipmapLinear : TextureMinFilter.LinearMipmapNearest));
            gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
            gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.Repeat);
            gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.Repeat);
            return id;
        }

        private void Attribute(uint index, int components, int floatOffset, uint stride)
        {
            gl.VertexAttribPointer(index, components, VertexAttribPointerType.Float, false, stride, (void*)(floatOffset * sizeof(float)));
            gl.EnableVertexAttribArray(index);
        }

        private uint Compile(ShaderType type, string source)
        {
            var id = gl.CreateShader(type);
            gl.ShaderSource(id, source);
            gl.CompileShader(id);
            gl.GetShader(id, ShaderParameterName.CompileStatus, out var compiled);
            if (compiled == 0)
                throw new InvalidOperationException($"Object {type} compile failed: " + gl.GetShaderInfoLog(id));
            return id;
        }

        public void Dispose()
        {
            foreach (var draw in draws.Concat(skyDraws))
            {
                gl.DeleteVertexArray(draw.Vao);
                gl.DeleteBuffer(draw.Vbo);
            }

            foreach (var texture in textures.Values)
                gl.DeleteTexture(texture);

            gl.DeleteProgram(program);
        }
    }
}
