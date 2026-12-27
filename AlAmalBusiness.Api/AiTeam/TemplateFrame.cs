using SkiaSharp;

namespace AlAmalBusiness.Api.AiTeam
{
    // A template with a big white photo area is put together by the server,
    // not by the image model: the model draws only the photograph, full
    // bleed, and the template goes on top of it with its photo area cut out.
    // The model, asked to draw the post IN the template, sometimes framed the
    // photo inside the white area instead of filling it; this way the photo
    // always fills it, and the logo, shapes and print stay the template's own.
    internal static class TemplateFrame
    {
        private const int Open = 8;            // px: thinner white lines stay part of the frame
        private const float MinShare = 0.2f;   // a photo area is at least 20% of the picture
        private const int MinLine = 1500;      // px: a white line this big is design, not a rim
        private const int LightMin = 222;      // darkest channel of a photo-area pixel
        private const int Near = 28;           // px from the photo area where pale edges fade
        private const int PaleFrom = 185, PaleTo = LightMin; // darkest channel: solid .. gone

        // The template at the post size and how much of it covers the photo
        // (255 = the template, 0 = the photo shows); null when it has no photo area.
        internal sealed class Frame : IDisposable
        {
            public required SKBitmap Template { get; init; }
            public required byte[] Alpha { get; init; }
            public void Dispose() => Template.Dispose();
        }

        public static Frame? Build(byte[] template, int width, int height)
        {
            using var source = SKBitmap.Decode(template);
            if (source == null) return null;
            var tpl = TemplateFooter.CoverCrop(source, width, height);
            var alpha = PhotoArea(tpl);
            if (alpha == null) { tpl.Dispose(); return null; }
            return new Frame { Template = tpl, Alpha = alpha };
        }

        public static bool HasPhotoArea(byte[] template, int width, int height)
        {
            using var f = Build(template, width, height);
            return f != null;
        }

        // The template over what the canvas holds, its photo area left open.
        public static void Draw(SKCanvas canvas, Frame f)
        {
            int w = f.Template.Width, h = f.Template.Height;
            using var layer = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul));
            var tp = f.Template.GetPixelSpan();
            var lp = layer.GetPixelSpan();
            int ts = f.Template.RowBytes, ls = layer.RowBytes;
            for (var y = 0; y < h; y++)
                for (var x = 0; x < w; x++)
                {
                    var a = f.Alpha[y * w + x];
                    int o = y * ts + x * 4, t = y * ls + x * 4;
                    lp[t] = (byte)(tp[o] * a / 255); lp[t + 1] = (byte)(tp[o + 1] * a / 255);
                    lp[t + 2] = (byte)(tp[o + 2] * a / 255); lp[t + 3] = a;
                }
            using var image = SKImage.FromBitmap(layer);
            canvas.DrawImage(image, 0, 0, new SKSamplingOptions(SKFilterMode.Nearest));
        }

        // How far a picture already shows the template's frame (mean channel
        // difference over the frame): small for a post the model drew in
        // the template, large for a bare photograph.
        public static float FrameDifference(SKBitmap picture, Frame f)
        {
            int w = f.Template.Width, h = f.Template.Height;
            var tp = f.Template.GetPixelSpan();
            var pp = picture.GetPixelSpan();
            long sum = 0, n = 0;
            for (var y = 0; y < h; y += 2)
                for (var x = 0; x < w; x += 2)
                {
                    if (f.Alpha[y * w + x] != 255) continue;
                    int o = y * f.Template.RowBytes + x * 4, p = y * picture.RowBytes + x * 4;
                    sum += Math.Abs(tp[o] - pp[p]) + Math.Abs(tp[o + 1] - pp[p + 1]) + Math.Abs(tp[o + 2] - pp[p + 2]);
                    n += 3;
                }
            return n == 0 ? 255 : (float)sum / n;
        }

        // The photo area: the largest light, near-grey region, once lines
        // thinner than 2*Open px are taken out of it (a white swoosh or edge
        // stays the template's). The white contact bar is its own smaller
        // region and stays too.
        private static byte[]? PhotoArea(SKBitmap tpl)
        {
            int w = tpl.Width, h = tpl.Height, n = w * h;
            var px = tpl.GetPixelSpan();
            var light = new bool[n];
            for (var y = 0; y < h; y++)
                for (var x = 0; x < w; x++)
                {
                    var o = y * tpl.RowBytes + x * 4;
                    int r = px[o], g = px[o + 1], b = px[o + 2];
                    int mn = Math.Min(r, Math.Min(g, b)), mx = Math.Max(r, Math.Max(g, b));
                    light[y * w + x] = mn >= LightMin && mx - mn <= 30;
                }

            // Opening: erode, then dilate, with a (2*Open+1) square.
            var full = (2 * Open + 1) * (2 * Open + 1);
            var eroded = BoxCount(light, w, h, Open);
            var core = new bool[n];
            for (var i = 0; i < n; i++) core[i] = eroded[i] == full;
            var grown = BoxCount(core, w, h, Open);
            var opened = new bool[n];
            for (var i = 0; i < n; i++) opened[i] = grown[i] > 0 && light[i];

            // The largest region of it.
            var (label, sizes) = Regions(opened, w, h);
            int best = 0, bestSize = 0;
            for (var k = 1; k < sizes.Count; k++) if (sizes[k] > bestSize) { bestSize = sizes[k]; best = k; }
            if (bestSize < n * MinShare) return null;

            // 255 off the photo area, 0 on it.
            var hard = new bool[n];
            var region = new bool[n];
            for (var i = 0; i < n; i++) { region[i] = label[i] == best; hard[i] = !region[i]; }
            var near = BoxCount(region, w, h, Near);
            // Pure white next to the photo area: a long line of it (a
            // swoosh) is design and stays; short bits are the rims of pale
            // shapes and fade like them.
            var white = new bool[n];
            for (var i = 0; i < n; i++)
            {
                if (!hard[i] || near[i] == 0) continue;
                var o = (i / w) * tpl.RowBytes + (i % w) * 4;
                int mn = Math.Min(px[o], Math.Min(px[o + 1], px[o + 2])), mx = Math.Max(px[o], Math.Max(px[o + 1], px[o + 2]));
                white[i] = mn >= 248 && mx - mn <= 6;
            }
            var (whiteLabel, whiteSizes) = Regions(white, w, h);
            var alpha = new byte[n];
            for (var i = 0; i < n; i++)
            {
                // The photo area itself is all photo; the template's own
                // antialiased edges soften the line along it.
                if (region[i]) { alpha[i] = 0; continue; }
                var a = 255;
                // Close to the photo area the template's pale edges (a fading
                // wave tip, the soft rim of a logo) fade into the photo by
                // how pale they are, so no hard cut-out shows. Pure white
                // (a swoosh line) stays.
                if (near[i] > 0 && hard[i])
                {
                    var o = (i / w) * tpl.RowBytes + (i % w) * 4;
                    int mn = Math.Min(px[o], Math.Min(px[o + 1], px[o + 2])), mx = Math.Max(px[o], Math.Max(px[o + 1], px[o + 2]));
                    if (!white[i] || whiteSizes[whiteLabel[i]] < MinLine)
                    {
                        var pale = Math.Clamp((mn - PaleFrom) / (float)(PaleTo - PaleFrom), 0f, 1f);
                        a = Math.Min(a, (int)(255 * (1 - pale)));
                    }
                }
                alpha[i] = (byte)a;
            }
            return alpha;
        }

        // 4-connected regions of m: a label per pixel (0 = not in m) and
        // each label's size (sizes[0] unused).
        private static (int[] label, List<int> sizes) Regions(bool[] m, int w, int h)
        {
            var n = w * h;
            var label = new int[n];
            var queue = new int[n];
            var sizes = new List<int> { 0 };
            for (var i = 0; i < n; i++)
            {
                if (!m[i] || label[i] != 0) continue;
                var id = sizes.Count;
                int head = 0, tail = 0;
                queue[tail++] = i; label[i] = id;
                while (head < tail)
                {
                    var c = queue[head++];
                    int cx = c % w, cy = c / w;
                    if (cx > 0) Visit(c - 1);
                    if (cx < w - 1) Visit(c + 1);
                    if (cy > 0) Visit(c - w);
                    if (cy < h - 1) Visit(c + w);
                }
                sizes.Add(tail);

                void Visit(int j)
                {
                    if (m[j] && label[j] == 0) { label[j] = id; queue[tail++] = j; }
                }
            }
            return (label, sizes);
        }

        // For each pixel, how many set pixels are in the square of radius r
        // around it (clipped at the picture's edges).
        private static int[] BoxCount(bool[] m, int w, int h, int r)
        {
            var sum = new int[(w + 1) * (h + 1)];
            for (var y = 0; y < h; y++)
            {
                var row = 0;
                for (var x = 0; x < w; x++)
                {
                    row += m[y * w + x] ? 1 : 0;
                    sum[(y + 1) * (w + 1) + x + 1] = sum[y * (w + 1) + x + 1] + row;
                }
            }
            var count = new int[w * h];
            for (var y = 0; y < h; y++)
            {
                int y0 = Math.Max(0, y - r), y1 = Math.Min(h, y + r + 1);
                for (var x = 0; x < w; x++)
                {
                    int x0 = Math.Max(0, x - r), x1 = Math.Min(w, x + r + 1);
                    count[y * w + x] = sum[y1 * (w + 1) + x1] - sum[y0 * (w + 1) + x1] - sum[y1 * (w + 1) + x0] + sum[y0 * (w + 1) + x0];
                }
            }
            // Clipped squares at the edges hold fewer pixels: count what is
            // outside as set, so the edge alone doesn't erode the area.
            for (var y = 0; y < h; y++)
            {
                int ny = Math.Min(h, y + r + 1) - Math.Max(0, y - r);
                for (var x = 0; x < w; x++)
                {
                    int nx = Math.Min(w, x + r + 1) - Math.Max(0, x - r);
                    var i = y * w + x;
                    if (m[i] || count[i] > 0) count[i] += (2 * r + 1) * (2 * r + 1) - nx * ny;
                }
            }
            return count;
        }
    }
}
