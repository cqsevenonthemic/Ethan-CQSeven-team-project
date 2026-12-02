using System;
using System.Collections.Generic;
using UnityEngine;

namespace Ethan.CQSeven.RobotSim
{
    /// <summary>
    /// Procedural 2D chart renderer (180x84) for visualizing Q-Learning episode step convergence.
    /// Renders deep-space grid lines, semi-transparent cyan area fill, glowing electric-cyan (#38E8FF)
    /// convergence polyline, optional theoretical exact-bound guide, and terminal emerald (#2CE888) dot.
    /// </summary>
    public sealed class RlCurveRenderer : IDisposable
    {
        public const int CurveWidth = 180;
        public const int CurveHeight = 84;

        private const int PadLeft = 8;
        private const int PadRight = 10;
        private const int PadBottom = 10;
        private const int PadTop = 10;

        private Texture2D _curveTexture;
        private Color32[] _pixels;

        public Texture2D CurveTexture => _curveTexture;

        public void InitTexture()
        {
            if (_curveTexture != null)
                Dispose();

            _curveTexture = new Texture2D(CurveWidth, CurveHeight, TextureFormat.RGBA32, false);
            _curveTexture.filterMode = FilterMode.Bilinear;
            _curveTexture.wrapMode = TextureWrapMode.Clamp;
            _pixels = new Color32[CurveWidth * CurveHeight];
            DrawCurve(null, null);
        }

        public void DrawCurve(IList<int> episodeSteps, int? exactSteps)
        {
            if (_curveTexture == null || _pixels == null)
                return;

            var bgColor = new Color32(7, 13, 22, 255);
            var gridColor = new Color32(60, 106, 148, 45);
            var standbyLineColor = new Color32(56, 232, 255, 58);

            for (var i = 0; i < _pixels.Length; i++)
                _pixels[i] = bgColor;

            // 3 subtle horizontal grid lines
            int[] gridYs = { 21, 42, 63 };
            for (var g = 0; g < gridYs.Length; g++)
            {
                var gy = gridYs[g];
                for (var x = PadLeft; x <= CurveWidth - PadRight; x++)
                    BlendPixel(x, gy, gridColor);
            }

            // Standby state before /plan_summary arrives
            if (episodeSteps == null || episodeSteps.Count == 0)
            {
                var midY = CurveHeight / 2;
                for (var x = PadLeft; x <= CurveWidth - PadRight; x++)
                {
                    if ((x / 4) % 2 == 0)
                        BlendPixel(x, midY, standbyLineColor);
                }
                _curveTexture.SetPixels32(_pixels);
                _curveTexture.Apply(false);
                return;
            }

            var minSteps = int.MaxValue;
            var maxSteps = int.MinValue;
            for (var i = 0; i < episodeSteps.Count; i++)
            {
                var v = episodeSteps[i];
                if (v < minSteps) minSteps = v;
                if (v > maxSteps) maxSteps = v;
            }
            if (exactSteps.HasValue && exactSteps.Value > 0)
            {
                if (exactSteps.Value < minSteps) minSteps = exactSteps.Value;
                if (exactSteps.Value > maxSteps) maxSteps = exactSteps.Value;
            }

            // Ensure non-zero vertical range with comfortable breathing room
            var span = maxSteps - minSteps;
            var yMin = span <= 0 ? Mathf.Max(0f, minSteps - 10f) : Mathf.Max(0f, minSteps - span * 0.12f);
            var yMax = span <= 0 ? maxSteps + 10f : maxSteps + span * 0.10f;
            var yRange = Mathf.Max(1f, yMax - yMin);

            var plotW = CurveWidth - PadLeft - PadRight;
            var plotH = CurveHeight - PadBottom - PadTop;

            // Optional dashed emerald exact-steps lower bound reference line
            if (exactSteps.HasValue && exactSteps.Value > 0)
            {
                var exactNorm = Mathf.Clamp01((exactSteps.Value - yMin) / yRange);
                var exactY = PadBottom + Mathf.RoundToInt(exactNorm * plotH);
                var exactRefColor = new Color32(44, 232, 136, 80);
                for (var x = PadLeft; x <= PadLeft + plotW; x++)
                {
                    if ((x / 3) % 2 == 0)
                        BlendPixel(x, exactY, exactRefColor);
                }
            }

            var count = episodeSteps.Count;
            var pts = new Vector2[count == 1 ? 2 : count];
            if (count == 1)
            {
                var norm = Mathf.Clamp01((episodeSteps[0] - yMin) / yRange);
                var py = PadBottom + norm * plotH;
                pts[0] = new Vector2(PadLeft, py);
                pts[1] = new Vector2(PadLeft + plotW, py);
            }
            else
            {
                for (var i = 0; i < count; i++)
                {
                    var tx = i / (float)(count - 1);
                    var norm = Mathf.Clamp01((episodeSteps[i] - yMin) / yRange);
                    pts[i] = new Vector2(PadLeft + tx * plotW, PadBottom + norm * plotH);
                }
            }

            // 1. Semi-transparent electric-cyan vertical gradient area fill under the polyline
            var segIdx = 0;
            for (var x = PadLeft; x <= PadLeft + plotW; x++)
            {
                while (segIdx < pts.Length - 2 && pts[segIdx + 1].x < x)
                    segIdx++;

                var p0 = pts[segIdx];
                var p1 = pts[segIdx + 1];
                var dx = p1.x - p0.x;
                var t = dx > 0.0001f ? Mathf.Clamp01((x - p0.x) / dx) : 0f;
                var curveY = Mathf.RoundToInt(Mathf.Lerp(p0.y, p1.y, t));

                for (var y = PadBottom; y <= curveY; y++)
                {
                    var vNorm = curveY > PadBottom ? (y - PadBottom) / (float)(curveY - PadBottom) : 1f;
                    var alpha = (byte)Mathf.RoundToInt(Mathf.Lerp(10f, 88f, vNorm * vNorm));
                    BlendPixel(x, y, new Color32(56, 232, 255, alpha));
                }
            }

            // 2. Outer soft glow + crisp #38E8FF polyline
            var glowCyan = new Color32(56, 232, 255, 70);
            var coreCyan = new Color32(56, 232, 255, 255);
            for (var i = 0; i < pts.Length - 1; i++)
            {
                var x0 = Mathf.RoundToInt(pts[i].x);
                var y0 = Mathf.RoundToInt(pts[i].y);
                var x1 = Mathf.RoundToInt(pts[i + 1].x);
                var y1 = Mathf.RoundToInt(pts[i + 1].y);
                DrawThickSegment(x0, y0, x1, y1, 2, glowCyan);
            }
            for (var i = 0; i < pts.Length - 1; i++)
            {
                var x0 = Mathf.RoundToInt(pts[i].x);
                var y0 = Mathf.RoundToInt(pts[i].y);
                var x1 = Mathf.RoundToInt(pts[i + 1].x);
                var y1 = Mathf.RoundToInt(pts[i + 1].y);
                DrawThickSegment(x0, y0, x1, y1, 1, coreCyan);
            }

            // 3. Terminal emerald-green (#2CE888) convergence marker
            var endPt = pts[pts.Length - 1];
            var ex = Mathf.RoundToInt(endPt.x);
            var ey = Mathf.RoundToInt(endPt.y);
            DrawFilledDisc(ex, ey, 5, new Color32(44, 232, 136, 75));
            DrawFilledDisc(ex, ey, 3, new Color32(44, 232, 136, 255));
            DrawFilledDisc(ex, ey, 1, new Color32(235, 255, 245, 255));

            _curveTexture.SetPixels32(_pixels);
            _curveTexture.Apply(false);
        }

        private void DrawThickSegment(int x0, int y0, int x1, int y1, int halfThickness, Color32 color)
        {
            int dx = Math.Abs(x1 - x0), sx = x0 < x1 ? 1 : -1;
            int dy = -Math.Abs(y1 - y0), sy = y0 < y1 ? 1 : -1;
            int err = dx + dy, e2;

            while (true)
            {
                if (halfThickness <= 1)
                {
                    BlendPixel(x0, y0, color);
                    BlendPixel(x0, y0 + 1, new Color32(color.r, color.g, color.b, (byte)(color.a * 0.55f)));
                }
                else
                {
                    for (var oy = -1; oy <= 1; oy++)
                    for (var ox = -1; ox <= 1; ox++)
                        BlendPixel(x0 + ox, y0 + oy, color);
                }

                if (x0 == x1 && y0 == y1) break;
                e2 = 2 * err;
                if (e2 >= dy) { err += dy; x0 += sx; }
                if (e2 <= dx) { err += dx; y0 += sy; }
            }
        }

        private void DrawFilledDisc(int cx, int cy, int radius, Color32 color)
        {
            for (var y = -radius; y <= radius; y++)
            for (var x = -radius; x <= radius; x++)
            {
                if (x * x + y * y <= radius * radius + 1)
                    BlendPixel(cx + x, cy + y, color);
            }
        }

        private void BlendPixel(int x, int y, Color32 color)
        {
            if (x < 0 || x >= CurveWidth || y < 0 || y >= CurveHeight)
                return;

            var idx = y * CurveWidth + x;
            if (color.a == 255)
            {
                _pixels[idx] = color;
            }
            else
            {
                var bg = _pixels[idx];
                var a = color.a / 255f;
                _pixels[idx] = new Color32(
                    (byte)(color.r * a + bg.r * (1f - a)),
                    (byte)(color.g * a + bg.g * (1f - a)),
                    (byte)(color.b * a + bg.b * (1f - a)),
                    255);
            }
        }

        public void Dispose()
        {
            if (_curveTexture != null)
            {
                if (Application.isPlaying)
                    UnityEngine.Object.Destroy(_curveTexture);
                else
                    UnityEngine.Object.DestroyImmediate(_curveTexture);
                _curveTexture = null;
            }
            _pixels = null;
        }
    }
}
