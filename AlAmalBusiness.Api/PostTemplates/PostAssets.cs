using System.Text;

namespace AlAmalBusiness.Api.PostTemplates
{
    // What every post template gets from the server, never from the web:
    // IBM Plex Sans Arabic (SIL OFL, Assets/OFL-IBM-Plex.txt) as the family
    // "Amal" in weights 500 and 700, and the hospital's logo file.
    internal static class PostAssets
    {
        private static readonly Lazy<string> Faces = new(() =>
        {
            var css = new StringBuilder();
            foreach (var weight in new[] { 500, 700 })
                foreach (var (set, range) in new[] { ("ar", "U+0600-06FF,U+0750-077F,U+200C-200F,U+FB50-FDFF,U+FE70-FEFF"), ("la", "U+0000-00FF,U+2000-206F") })
                    css.Append("@font-face{font-family:Amal;font-style:normal;font-weight:").Append(weight)
                        .Append(";src:url(data:font/woff2;base64,").Append(Convert.ToBase64String(Read($"PostTemplates.{set}{weight}.woff2")))
                        .Append(") format('woff2');unicode-range:").Append(range).Append('}');
            return css.ToString();
        });

        private static readonly Lazy<string> Logo = new(() => "data:image/png;base64," + Convert.ToBase64String(Read("AiTeam.logo.png")));

        public static string FontFaces => Faces.Value;
        public static string LogoDataUrl => Logo.Value;

        private static byte[] Read(string name)
        {
            using var s = typeof(PostAssets).Assembly.GetManifestResourceStream(name)
                ?? throw new InvalidOperationException($"The embedded asset {name} is missing.");
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            return ms.ToArray();
        }
    }
}
