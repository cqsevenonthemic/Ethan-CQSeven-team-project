using System;
using UnityEngine;

namespace Ethan.CQSeven.RobotSim
{
    /// <summary>
    /// Renders the real-time 2D LiDAR polar scope texture (312x190) with 180-degree forward sector fill,
    /// smooth angular gradient from left warm orange-red (#FF6E30) to right electric cyan (#38E8FF),
    /// distance grid arcs, blind zone indicator, radial angle guides, and glowing hit point clouds.
    /// </summary>
    public sealed class LidarRadarRenderer : IDisposable
    {
        public const int RadarWidth = 312;
        public const int RadarHeight = 190;

        // Exact palette stops: Left #FF6E30 -> Mid vibrant aqua-gold -> Right #38E8FF
        private static readonly Color LeftOrangeRed = new Color(1.000f, 0.431f, 0.188f, 1f);
        private static readonly Color MidSolarAqua = new Color(0.450f, 0.860f, 0.920f, 1f);
        private static readonly Color RightElectricCyan = new Color(0.220f, 0.910f, 1.000f, 1f);

        private Texture2D _radarTexture;
        private Color32[] _radarPixels;

        public Texture2D RadarTexture => _radarTexture;

        public void InitRadarTexture()
        {
            if (_radarTexture != null)
                Dispose();

            _radarTexture = new Texture2D(RadarWidth, RadarHeight, TextureFormat.RGBA32, false);
            _radarTexture.filterMode = FilterMode.Bilinear;
            _radarTexture.wrapMode = TextureWrapMode.Clamp;
            _radarPixels = new Color32[RadarWidth * RadarHeight];
        }

        public void DrawEmptyRadarScope()
        {
            RenderRadarScope(null, 4.5f, 0.15f);
        }

        public void RenderRadarScope(LidarRaySample[] rays, float maxRange, float minRange)
        {
            if (_radarPixels == null || _radarTexture == null)
                return;

            var bgColor = new Color32(7, 13, 22, 255);
            var gridColor = new Color32(42, 82, 118, 90);
            var blindColor = new Color32(195, 62, 52, 175);
            var robotColor = new Color32(56, 232, 255, 255);

            for (var i = 0; i < _radarPixels.Length; i++)
                _radarPixels[i] = bgColor;

            var cx = RadarWidth / 2;
            var cy = 16;
            var maxRadius = 160f;
            var scale = maxRadius / Mathf.Max(0.1f, maxRange);

            // 1. Soft gradient sector fill & ray beams (drawn under grid rings for clean depth)
            if (rays != null && rays.Length > 0)
            {
                var minR = minRange * scale;
                for (var i = 0; i < rays.Length; i++)
                {
                    var ray = rays[i];
                    var angleDeg = ray.RelativeAngleDegrees;
                    var gradColor = EvaluateAngleGradient(angleDeg);
                    var dist = ray.HasHit ? Mathf.Min(ray.Distance, maxRange) : maxRange;
                    var hitR = dist * scale;

                    // Sub-sample 2 micro-angles around each ray so the 180-degree fan is smooth without moire gaps
                    for (var sub = -1; sub <= 1; sub += 2)
                    {
                        var rad = (angleDeg + sub * 0.35f) * Mathf.Deg2Rad;
                        var sinA = Mathf.Sin(rad);
                        var cosA = Mathf.Cos(rad);
                        DrawGradientSectorRay(cx, cy, sinA, cosA, minR, hitR, maxRadius, gradColor, ray.HasHit);
                    }
                }
            }

            // 2. Polar distance rings: 1m, 2m, 3m, 4.5m
            float[] ringDistances = { 1.0f, 2.0f, 3.0f, 4.5f };
            for (var d = 0; d < ringDistances.Length; d++)
            {
                var r = ringDistances[d] * scale;
                DrawSemiCircleRing(cx, cy, r, gridColor);
            }

            // 3. Blind zone ring (0.15m)
            DrawSemiCircleRing(cx, cy, minRange * scale, blindColor);

            // 4. Radial angle guide lines: -90, -45, 0, +45, +90
            float[] guideAngles = { -90f, -45f, 0f, 45f, 90f };
            for (var a = 0; a < guideAngles.Length; a++)
            {
                var rad = guideAngles[a] * Mathf.Deg2Rad;
                var gx = Mathf.RoundToInt(cx + maxRadius * Mathf.Sin(rad));
                var gy = Mathf.RoundToInt(cy + maxRadius * Mathf.Cos(rad));
                DrawLine(cx, cy, gx, gy, gridColor);
            }

            // 5. Glowing hit point cloud dots with #FF6E30 -> #38E8FF smooth gradient
            if (rays != null)
            {
                for (var i = 0; i < rays.Length; i++)
                {
                    var ray = rays[i];
                    if (!ray.HasHit || ray.Distance < minRange)
                        continue;

                    var rad = ray.RelativeAngleDegrees * Mathf.Deg2Rad;
                    var r = Mathf.Min(ray.Distance, maxRange) * scale;
                    var hx = Mathf.RoundToInt(cx + r * Mathf.Sin(rad));
                    var hy = Mathf.RoundToInt(cy + r * Mathf.Cos(rad));

                    var baseCol = EvaluateAngleGradient(ray.RelativeAngleDegrees);
                    var haloCol = ToColor32(baseCol, 72);
                    var coreCol = ToColor32(Color.Lerp(baseCol, Color.white, 0.22f), 255);

                    DrawDot(hx, hy, 3, haloCol);
                    DrawDot(hx, hy, 1, coreCol);
                }
            }

            // 6. Robot forward heading cursor at origin
            DrawTriangle(cx, cy + 10, cx - 6, cy, cx + 6, cy, robotColor);

            _radarTexture.SetPixels32(_radarPixels);
            _radarTexture.Apply(false);
        }

        private static Color EvaluateAngleGradient(float angleDeg)
        {
            var t = Mathf.Clamp01((angleDeg + 90f) / 180f);
            if (t < 0.55f)
            {
                var localT = t / 0.55f;
                return Color.Lerp(LeftOrangeRed, MidSolarAqua, localT * localT * (3f - 2f * localT));
            }
            else
            {
                var localT = (t - 0.55f) / 0.45f;
                return Color.Lerp(MidSolarAqua, RightElectricCyan, localT);
            }
        }

        private static Color32 ToColor32(Color c, byte alpha)
        {
            return new Color32(
                (byte)Mathf.Clamp(Mathf.RoundToInt(c.r * 255f), 0, 255),
                (byte)Mathf.Clamp(Mathf.RoundToInt(c.g * 255f), 0, 255),
                (byte)Mathf.Clamp(Mathf.RoundToInt(c.b * 255f), 0, 255),
                alpha);
        }

        private void DrawGradientSectorRay(int cx, int cy, float sinA, float cosA,
            float startR, float endR, float maxR, Color gradColor, bool hasHit)
        {
            var steps = Mathf.CeilToInt(endR - startR);
            if (steps <= 0) return;

            for (var s = 0; s <= steps; s++)
            {
                var curR = startR + s;
                var norm = Mathf.Clamp01(curR / Mathf.Max(1f, maxR));
                var alpha = hasHit
                    ? (byte)Mathf.RoundToInt(Mathf.Lerp(16f, 44f, norm))
                    : (byte)Mathf.RoundToInt(Mathf.Lerp(12f, 22f, norm));
                var x = Mathf.RoundToInt(cx + curR * sinA);
                var y = Mathf.RoundToInt(cy + curR * cosA);
                SetPixelSafe(x, y, ToColor32(gradColor, alpha));
            }
        }

        private void DrawSemiCircleRing(int cx, int cy, float radius, Color32 color)
        {
            var rInt = Mathf.RoundToInt(radius);
            if (rInt <= 0) return;

            for (var deg = -90f; deg <= 90f; deg += 1.2f)
            {
                var rad = deg * Mathf.Deg2Rad;
                var x = Mathf.RoundToInt(cx + radius * Mathf.Sin(rad));
                var y = Mathf.RoundToInt(cy + radius * Mathf.Cos(rad));
                SetPixelSafe(x, y, color);
            }
        }

        private void DrawLine(int x0, int y0, int x1, int y1, Color32 color)
        {
            int dx = Math.Abs(x1 - x0), sx = x0 < x1 ? 1 : -1;
            int dy = -Math.Abs(y1 - y0), sy = y0 < y1 ? 1 : -1;
            int err = dx + dy, e2;

            while (true)
            {
                SetPixelSafe(x0, y0, color);
                if (x0 == x1 && y0 == y1) break;
                e2 = 2 * err;
                if (e2 >= dy) { err += dy; x0 += sx; }
                if (e2 <= dx) { err += dx; y0 += sy; }
            }
        }

        private void DrawDot(int cx, int cy, int radius, Color32 color)
        {
            for (var y = -radius; y <= radius; y++)
            for (var x = -radius; x <= radius; x++)
            {
                if (x * x + y * y <= radius * radius + 1)
                    SetPixelSafe(cx + x, cy + y, color);
            }
        }

        private void DrawTriangle(int x0, int y0, int x1, int y1, int x2, int y2, Color32 color)
        {
            DrawLine(x0, y0, x1, y1, color);
            DrawLine(x1, y1, x2, y2, color);
            DrawLine(x2, y2, x0, y0, color);
            SetPixelSafe(x0, y0 - 1, color);
            SetPixelSafe(x0, y0 - 2, color);
        }

        private void SetPixelSafe(int x, int y, Color32 color)
        {
            if (x >= 0 && x < RadarWidth && y >= 0 && y < RadarHeight)
            {
                var idx = y * RadarWidth + x;
                if (color.a == 255)
                    _radarPixels[idx] = color;
                else
                {
                    var bg = _radarPixels[idx];
                    var a = color.a / 255f;
                    _radarPixels[idx] = new Color32(
                        (byte)(color.r * a + bg.r * (1f - a)),
                        (byte)(color.g * a + bg.g * (1f - a)),
                        (byte)(color.b * a + bg.b * (1f - a)),
                        255);
                }
            }
        }

        public void Dispose()
        {
            if (_radarTexture != null)
            {
                if (Application.isPlaying)
                    UnityEngine.Object.Destroy(_radarTexture);
                else
                    UnityEngine.Object.DestroyImmediate(_radarTexture);
                _radarTexture = null;
            }
            _radarPixels = null;
        }
    }
}
