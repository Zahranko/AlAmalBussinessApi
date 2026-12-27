using SkiaSharp;

namespace AlAmalBusiness.Api.AiTeam
{
    // The image model redraws the whole template, so small print such as the
    // contact bar (phone, address, website) comes back soft, and the shade
    // behind the words then dims it. After the words are on, the template's
    // own footer is put back over the bottom band: only what stands out from
    // the band's background (the bar, its icons and print), so the picture's
    // background stays and no seam shows.
    internal static class TemplateFooter
    {
        private const float Near = 40, Far = 110; // colour distance: background .. footer
        private const int Fade = 12;              // px faded in at the top of the band

        public static void Restore(SKCanvas canvas, byte[] template, int width, int height, float bandTop)
        {
            using var source = SKBitmap.Decode(template);
            if (source == null) return;
            using var tpl = CoverCrop(source, width, height);
            var top = Math.Clamp((int)bandTop, 0, height);
            if (top >= height) return;

            var px = tpl.GetPixelSpan();
            var stride = tpl.RowBytes;

            using var layer = new SKBitmap(new SKImageInfo(width, height - top, SKColorType.Rgba8888, SKAlphaType.Premul));
            var lp = layer.GetPixelSpan();
            var ls = layer.RowBytes;
            for (var y = top; y < height; y++)
            {
                var edge = Math.Min(1f, (y - top) / (float)Fade);
                // The row's background: its left and right edges, blended
                // across (a footer bar doesn't touch the picture's sides).
                var (lr, lg, lb) = Strip(px, y * stride, 0);
                var (rr, rg, rb) = Strip(px, y * stride, width - Side);
                for (var x = 0; x < width; x++)
                {
                    var o = y * stride + x * 4;
                    int r = px[o], g = px[o + 1], b = px[o + 2];
                    var f = (float)x / (width - 1);
                    float br = lr + (rr - lr) * f, bgc = lg + (rg - lg) * f, bb = lb + (rb - lb) * f;
                    var d = MathF.Sqrt((r - br) * (r - br) + (g - bgc) * (g - bgc) + (b - bb) * (b - bb));
                    var a = Math.Clamp((d - Near) / (Far - Near), 0f, 1f) * edge;
                    var t = (y - top) * ls + x * 4;
                    lp[t] = (byte)(r * a); lp[t + 1] = (byte)(g * a); lp[t + 2] = (byte)(b * a); lp[t + 3] = (byte)(255 * a);
                }
            }
            using var image = SKImage.FromBitmap(layer);
            canvas.DrawImage(image, 0, top, new SKSamplingOptions(SKFilterMode.Nearest));
        }

        private const int Side = 6;

        // The mean colour of Side pixels from x on, in one row.
        private static (float r, float g, float b) Strip(ReadOnlySpan<byte> px, int row, int x)
        {
            float r = 0, g = 0, b = 0;
            for (var i = 0; i < Side; i++)
            {
                var o = row + (x + i) * 4;
                r += px[o]; g += px[o + 1]; b += px[o + 2];
            }
            return (r / Side, g / Side, b / Side);
        }

        // The same cover-crop the drawn picture gets, so the two line up.
        internal static SKBitmap CoverCrop(SKBitmap source, int width, int height)
        {
            var bmp = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
            using var canvas = new SKCanvas(bmp);
            canvas.Clear(SKColors.White);
            var scale = Math.Max((float)width / source.Width, (float)height / source.Height);
            var w = source.Width * scale;
            var h = source.Height * scale;
            using var src = SKImage.FromBitmap(source);
            canvas.DrawImage(src, SKRect.Create((width - w) / 2, (height - h) / 2, w, h), new SKSamplingOptions(SKCubicResampler.Mitchell));
            canvas.Flush();
            return bmp;
        }
    }
}
