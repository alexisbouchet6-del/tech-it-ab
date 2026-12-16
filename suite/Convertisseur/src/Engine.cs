// Convertisseur - moteur : formats, FFmpeg (audio / vidéo), Magick.NET (images), PDFium (PDF -> image), Microsoft Office (documents)
// Développé by alex.b

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using AlexB;
using ImageMagick;
using Microsoft.Win32;

namespace Convertisseur
{
    enum Kind { Audio, Video, Image, Pdf, Word, Excel, Slides }

    class Target
    {
        public string Ext, Label;
        public Target(string ext, string label) { Ext = ext; Label = label; }
        public override string ToString() { return Label; }
    }

    // ===================================================================== Formats pris en charge
    static class Formats
    {
        public static readonly Dictionary<string, Kind> Input = new Dictionary<string, Kind>(StringComparer.OrdinalIgnoreCase);
        public static readonly Dictionary<Kind, string[]> Outputs = new Dictionary<Kind, string[]>();
        static readonly Dictionary<string, string> Labels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        static Formats()
        {
            Action<Kind, string> m = (k, exts) => { foreach (var e in exts.Split(' ')) Input[e] = k; };
            m(Kind.Audio, "mp3 wav flac aac m4a ogg oga opus wma aif aiff amr ac3");
            m(Kind.Video, "mp4 mkv avi mov webm wmv flv m4v mpg mpeg 3gp ts mts m2ts vob");
            m(Kind.Image, "jpg jpeg jfif png webp bmp gif tif tiff ico heic heif");
            m(Kind.Pdf, "pdf");
            m(Kind.Word, "doc docx docm dot dotx odt rtf txt");
            m(Kind.Excel, "xls xlsx xlsm xlsb ods csv");
            m(Kind.Slides, "ppt pptx pptm pps ppsx odp");

            Outputs[Kind.Audio] = new[] { "mp3", "wav", "flac", "m4a", "ogg", "opus", "wma" };
            Outputs[Kind.Video] = new[] { "mp4", "mkv", "avi", "mov", "webm", "wmv", "gif", "mp3", "wav", "m4a", "flac", "ogg" };
            Outputs[Kind.Image] = new[] { "jpg", "png", "webp", "bmp", "gif", "tiff", "ico", "pdf" };
            Outputs[Kind.Pdf] = new[] { "docx", "png", "jpg", "txt" };
            Outputs[Kind.Word] = new[] { "pdf", "docx", "doc", "odt", "rtf", "txt" };
            Outputs[Kind.Excel] = new[] { "pdf", "xlsx", "xls", "ods", "csv" };
            Outputs[Kind.Slides] = new[] { "pdf", "pptx", "ppt", "odp" };

            Action<string, string> l = (e, t) => Labels[e] = e.ToUpperInvariant() + "  ·  " + t;
            l("mp3", "audio"); l("wav", "audio sans perte"); l("flac", "audio sans perte compressé"); l("m4a", "audio AAC"); l("ogg", "audio Vorbis");
            l("opus", "audio Opus"); l("wma", "audio Windows Media");
            l("mp4", "vidéo H.264, lisible partout"); l("mkv", "vidéo H.264"); l("avi", "vidéo MPEG-4"); l("mov", "vidéo H.264 (Apple)");
            l("webm", "vidéo VP9 (web)"); l("wmv", "vidéo Windows Media"); l("gif", "image animée / image");
            l("jpg", "image"); l("png", "image (transparence)"); l("webp", "image web"); l("bmp", "image non compressée"); l("tiff", "image");
            l("ico", "icône Windows"); l("pdf", "document PDF"); l("docx", "Word"); l("doc", "Word 97-2003"); l("odt", "OpenDocument texte");
            l("rtf", "texte enrichi"); l("txt", "texte brut (UTF-8)"); l("xlsx", "Excel"); l("xls", "Excel 97-2003"); l("ods", "OpenDocument tableur");
            l("csv", "tableur texte (1re feuille)"); l("pptx", "PowerPoint"); l("ppt", "PowerPoint 97-2003"); l("odp", "OpenDocument présentation");
        }

        public static bool TryKind(string path, out Kind k)
        {
            return Input.TryGetValue(Ext(path), out k);
        }

        public static string Ext(string path)
        {
            var e = (Path.GetExtension(path) ?? "").TrimStart('.').ToLowerInvariant();
            if (e == "jpeg" || e == "jfif") return "jpg";
            if (e == "tif") return "tiff";
            if (e == "oga") return "ogg";
            return e;
        }

        // fichier cloud « disponible en ligne uniquement » (FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS / OFFLINE) : rien sur le disque local
        public static bool IsCloudOnly(string path)
        {
            try
            {
                var a = (int)File.GetAttributes(path);
                return (a & 0x400000) != 0 || (a & 0x40000) != 0 || (a & (int)FileAttributes.Offline) != 0;
            }
            catch { return false; }
        }

        public static string Label(string ext) { string s; return Labels.TryGetValue(ext, out s) ? s : ext.ToUpperInvariant(); }

        public static string KindName(Kind k)
        {
            switch (k)
            {
                case Kind.Audio: return "Audio";
                case Kind.Video: return "Vidéo";
                case Kind.Image: return "Image";
                case Kind.Pdf: return "PDF";
                case Kind.Word: return "Word / texte";
                case Kind.Excel: return "Tableur";
                default: return "Présentation";
            }
        }

        public static bool CanConvert(Kind k, string target) { return Outputs[k].Contains(target); }

        // formats proposés pour la file : union dans l'ordre des familles présentes
        public static List<Target> TargetsFor(IEnumerable<Kind> kinds)
        {
            var seen = new HashSet<string>(); var list = new List<Target>();
            foreach (var k in kinds.Distinct().OrderBy(x => (int)x))
                foreach (var e in Outputs[k]) if (seen.Add(e)) list.Add(new Target(e, Label(e)));
            return list;
        }

        // nom de sortie libre : jamais d'écrasement, « nom (2).ext » si besoin
        public static string FreeName(string dir, string baseName, string ext)
        {
            var p = Path.Combine(dir, baseName + "." + ext);
            for (int i = 2; File.Exists(p) || Directory.Exists(p); i++) p = Path.Combine(dir, baseName + " (" + i + ")." + ext);
            return p;
        }
    }

    // image déjà assez grande : comptée comme « ignorée », pas comme un échec
    class AlreadyLargeException : InvalidOperationException { public AlreadyLargeException(string m) : base(m) { } }

    class Options
    {
        public int Quality = 1;              // 0 compacte, 1 standard, 2 haute
        public string OutDir;                // null = même dossier que le fichier source
        public bool MergeImagesToPdf;
        public bool Enhance;                 // images : amélioration par IA (agrandissement)
        public int EnhanceMode;              // 0 auto (4K, sinon 1080p), 1 = 4K, 2 = 1080p
    }

    // ===================================================================== Emplacement des moteurs
    static class Engines
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr LoadLibraryEx(string path, IntPtr file, uint flags);
        const uint LOAD_WITH_ALTERED_SEARCH_PATH = 0x8;

        public static string Dir { get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "engines"); } }
        public static string FFmpeg { get { return Path.Combine(Dir, "ffmpeg.exe"); } }

        // Magick.NET (assemblies .NET) est rangé dans engines\ : on indique au chargeur où le trouver
        public static void HookAssemblies()
        {
            AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
            {
                var name = new AssemblyName(e.Name).Name;
                if (name != "Magick.NET-Q8-x64" && name != "Magick.NET.Core") return null;
                var p = Path.Combine(Dir, name + ".dll");
                return File.Exists(p) ? Assembly.LoadFrom(p) : null;
            };
        }

        // DLL natives chargées par chemin complet (jamais par recherche dans le dossier courant ou le PATH)
        static readonly HashSet<string> loaded = new HashSet<string>();
        public static void LoadNative(string dll)
        {
            lock (loaded)
            {
                if (loaded.Contains(dll)) return;
                var p = Path.Combine(Dir, dll);
                if (!File.Exists(p)) throw new FileNotFoundException("Moteur manquant : " + p + " (réinstalle le Convertisseur).");
                if (Environment.OSVersion.Platform == PlatformID.Win32NT && LoadLibraryEx(p, IntPtr.Zero, LOAD_WITH_ALTERED_SEARCH_PATH) == IntPtr.Zero)
                    throw new InvalidOperationException("Chargement impossible de " + dll + " (erreur " + Marshal.GetLastWin32Error() + ").");
                loaded.Add(dll);
            }
        }

        public static string Missing()
        {
            var need = new[] { "ffmpeg.exe", "Magick.NET-Q8-x64.dll", "Magick.NET.Core.dll", "Magick.Native-Q8-x64.dll", "pdfium.dll" };
            var miss = need.Where(f => !File.Exists(Path.Combine(Dir, f))).ToList();
            return miss.Count == 0 ? null : string.Join(", ", miss);
        }
    }

    // ===================================================================== Audio / vidéo : FFmpeg
    static class Media
    {
        static readonly Regex Dur = new Regex(@"Duration:\s*(\d+):(\d\d):(\d\d(?:\.\d+)?)", RegexOptions.Compiled);
        static readonly Regex Time = new Regex(@"time=\s*(\d+):(\d\d):(\d\d(?:\.\d+)?)", RegexOptions.Compiled);

        static double Sec(Match m)
        {
            return int.Parse(m.Groups[1].Value) * 3600 + int.Parse(m.Groups[2].Value) * 60 + double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
        }

        // paramètres d'encodage par format cible et niveau de qualité (0 compacte, 1 standard, 2 haute)
        public static string Codec(string ext, int q)
        {
            string crf = q == 0 ? "28" : q == 2 ? "18" : "23";
            string aac = q == 0 ? "128k" : q == 2 ? "256k" : "192k";
            switch (ext)
            {
                case "mp3": return "-vn -map_metadata 0 -c:a libmp3lame " + (q == 0 ? "-q:a 5" : q == 2 ? "-b:a 320k" : "-q:a 2");
                case "wav": return "-vn -c:a pcm_s16le";
                case "flac": return "-vn -map_metadata 0 -c:a flac";
                case "m4a": return "-vn -map_metadata 0 -c:a aac -b:a " + aac + " -movflags +faststart";
                case "ogg": return "-vn -map_metadata 0 -c:a libvorbis -q:a " + (q == 0 ? "3" : q == 2 ? "8" : "5");
                case "opus": return "-vn -map_metadata 0 -c:a libopus -b:a " + (q == 0 ? "64k" : q == 2 ? "192k" : "128k");
                case "wma": return "-vn -c:a wmav2 -b:a " + aac;
                case "mp4":
                case "mov":
                case "mkv":
                    return "-map 0:v:0 -map 0:a? -c:v libx264 -preset medium -crf " + crf + " -pix_fmt yuv420p -c:a aac -b:a " + aac
                        + (ext == "mkv" ? "" : " -movflags +faststart");
                case "avi": return "-map 0:v:0 -map 0:a:0? -c:v mpeg4 -vtag xvid -q:v " + (q == 0 ? "6" : q == 2 ? "2" : "4") + " -c:a libmp3lame -b:a " + aac;
                case "webm": return "-map 0:v:0 -map 0:a:0? -c:v libvpx-vp9 -b:v 0 -crf " + (q == 0 ? "38" : q == 2 ? "24" : "32") + " -row-mt 1 -deadline good -cpu-used 2 -c:a libopus -b:a 128k";
                case "wmv": return "-map 0:v:0 -map 0:a:0? -c:v wmv2 -q:v " + (q == 0 ? "8" : q == 2 ? "2" : "4") + " -c:a wmav2 -b:a " + aac;
                case "gif":
                    string w = q == 0 ? "320" : q == 2 ? "640" : "480", fps = q == 0 ? "10" : q == 2 ? "15" : "12";
                    return "-an -vf \"fps=" + fps + ",scale='min(" + w + ",iw)':-2:flags=lanczos,split[a][b];[a]palettegen=stats_mode=diff[p];[b][p]paletteuse=dither=bayer\" -loop 0";
            }
            throw new ArgumentException("Format non géré par FFmpeg : " + ext);
        }

        public static string Args(string src, string dst, string ext, int q)
        {
            return "-hide_banner -nostdin -n -i \"" + src + "\" " + Codec(ext, q) + " \"" + dst + "\"";
        }

        public static void Convert(string src, string dst, string ext, int q, Action<double> progress)
        {
            var ff = Engines.FFmpeg;
            if (!File.Exists(ff)) throw new FileNotFoundException("FFmpeg introuvable : " + ff);
            double total = 0;
            Action<string> onLine = line =>
            {
                var d = Dur.Match(line);
                if (d.Success && total <= 0) total = Sec(d);
                var t = Time.Match(line);
                if (t.Success && total > 0) progress(Math.Min(1, Sec(t) / total));
            };
            string output;
            int code = Proc.Run(ff, Args(src, dst, ext, q), -1, Encoding.UTF8, onLine, out output);
            if (code != 0)
            {
                Cleanup(dst);
                throw new InvalidOperationException(Explain(output));
            }
            if (!File.Exists(dst) || new FileInfo(dst).Length == 0) { Cleanup(dst); throw new InvalidOperationException("FFmpeg n'a produit aucun fichier."); }
        }

        // message lisible à partir de la sortie d'erreur FFmpeg
        public static string Explain(string output)
        {
            var o = output ?? "";
            if (o.Contains("does not contain any stream") || o.Contains("matches no streams")) return "aucune piste audio ou vidéo exploitable dans ce fichier";
            if (o.Contains("Invalid data found") || o.Contains("Error opening input")) return "fichier illisible ou endommagé";
            if (o.Contains("Permission denied")) return "accès refusé (dossier protégé ou fichier ouvert ailleurs)";
            if (o.Contains("No space left")) return "disque plein";
            var lines = o.Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0 && !x.StartsWith("Délai")).ToList();
            var last = lines.LastOrDefault(x => x.IndexOf("error", StringComparison.OrdinalIgnoreCase) >= 0) ?? lines.LastOrDefault() ?? "erreur inconnue";
            return "FFmpeg : " + (last.Length > 200 ? last.Substring(0, 200) + "…" : last);
        }

        // suppression du fichier de sortie partiel créé par NOUS (jamais un fichier de l'utilisateur)
        public static void Cleanup(string dst) { try { if (File.Exists(dst)) File.Delete(dst); } catch { } }
    }

    // ===================================================================== Images : Magick.NET
    static class Images
    {
        static bool init;
        static void Init()
        {
            if (init) return;
            Engines.LoadNative("Magick.Native-Q8-x64.dll");
            Init2();
            init = true;
        }

        // séparé pour que les types Magick ne soient résolus qu'après le chargement de la DLL native
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static void Init2()
        {
            MagickNET.SetNativeLibraryDirectory(Engines.Dir);
            MagickNET.SetTempDirectory(Path.GetTempPath());
            // garde-fous contre une image piégée (dimensions ou mémoire démesurées)
            ResourceLimits.Width = 30000; ResourceLimits.Height = 30000;
        }

        // le décodeur est imposé par l'extension : un fichier déguisé (SVG, MSL, script…) n'est jamais interprété
        static MagickFormat FormatOf(string ext)
        {
            switch (ext)
            {
                case "jpg": return MagickFormat.Jpeg;
                case "png": return MagickFormat.Png;
                case "webp": return MagickFormat.WebP;
                case "bmp": return MagickFormat.Bmp;
                case "gif": return MagickFormat.Gif;
                case "tiff": return MagickFormat.Tiff;
                case "ico": return MagickFormat.Ico;
                case "heic": return MagickFormat.Heic;
                case "heif": return MagickFormat.Heif;
                case "pdf": return MagickFormat.Pdf;
            }
            throw new ArgumentException("Format d'image non géré : " + ext);
        }

        static MagickReadSettings Read(string src) { return new MagickReadSettings { Format = FormatOf(Formats.Ext(src)) }; }

        // lecture du fichier par .NET (et non par ImageMagick) : un fichier « disponible en ligne » d'un dossier cloud
        // (OneDrive, Google Drive, Synology Drive…) est d'abord téléchargé par Windows ; un fichier vide est signalé clairement
        public const long MaxImageBytes = 1024L * 1024 * 1024;
        public static byte[] Bytes(string src)
        {
            var fi = new FileInfo(src);
            if (!fi.Exists) throw new FileNotFoundException("fichier introuvable : " + src);
            if (fi.Length > MaxImageBytes) throw new InvalidOperationException("image trop lourde (" + Fmt.Size(fi.Length) + ", 1 Go maximum)");
            var data = File.ReadAllBytes(src);
            if (data.Length == 0)
                throw new InvalidOperationException(Formats.IsCloudOnly(src)
                    ? "fichier resté dans le cloud (0 octet reçu) : clic droit > « Toujours conserver sur cet appareil », puis relance"
                    : "fichier vide (0 octet) : photo abîmée ou mal synchronisée, ouvre-la dans Photos pour vérifier");
            return data;
        }

        static void Prepare(MagickImage img, string ext, int q)
        {
            img.AutoOrient();                                  // photos de téléphone : rotation EXIF appliquée
            if ((ext == "jpg" || ext == "bmp" || ext == "pdf") && img.HasAlpha)
            {
                img.BackgroundColor = MagickColors.White;       // transparence -> fond blanc (JPG n'a pas d'alpha)
                img.Alpha(AlphaAction.Remove);
            }
            if (ext == "pdf")
            {
                // densité choisie pour que la page PDF ne dépasse pas le format A4 (8,27 x 11,69 pouces), sans perte de pixels
                double dpi = Math.Max(72, Math.Max(img.Width / 8.27, img.Height / 11.69));
                img.Density = new Density(dpi);
            }
            if (ext == "jpg" || ext == "webp" || ext == "pdf") img.Quality = (uint)(q == 0 ? 72 : q == 2 ? 95 : 88);
            if (ext == "ico")
            {
                img.Resize(256, 256);                           // proportions conservées
                img.Extent(256, 256, Gravity.Center, MagickColors.Transparent);
                img.Settings.SetDefine(MagickFormat.Ico, "auto-resize", "256,128,64,48,32,16");
            }
        }

        public static void Convert(string src, string dst, string ext, int q)
        {
            Init();
            Run(src, dst, ext, q);
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static void Run(string src, string dst, string ext, int q)
        {
            var se = Formats.Ext(src);
            try
            {
                if ((se == "gif" || se == "webp") && (ext == "gif" || ext == "webp"))
                {
                    // animation conservée
                    using (var c = new MagickImageCollection(Bytes(src), Read(src))) { c.Coalesce(); c.Write(dst, FormatOf(ext)); }
                    return;
                }
                using (var img = new MagickImage(Bytes(src), Read(src)))
                {
                    Prepare(img, ext, q);
                    img.Write(dst, FormatOf(ext));
                }
            }
            catch { Media.Cleanup(dst); throw; }
        }

        // ================================================================= Amélioration par IA (Real-ESRGAN x4plus via upscayl-bin, carte graphique Vulkan)
        public static readonly string[] EnhanceTargets = { "jpg", "png", "webp", "bmp", "tiff" };
        public const double MaxAiFactor = 5.0;        // au-delà, le 4K serait du flou : le mode Auto passe en 1080p

        // cadre cible selon l'orientation de la photo : 3840 x 2160 (4K UHD) ou 1920 x 1080 (Full HD)
        public static double Factor(uint w, uint h, bool uhd)
        {
            double bw = uhd ? 3840 : 1920, bh = uhd ? 2160 : 1080;
            if (h > w) { var t = bw; bw = bh; bh = t; }
            return Math.Min(bw / w, bh / h);
        }

        // décision 4K / 1080p : en mode Auto, 1080p si l'image est trop petite pour un 4K crédible ou si l'IA est indisponible
        public static bool ChooseUhd(int mode, uint w, uint h, bool aiAvailable)
        {
            if (mode == 1) return true;
            if (mode == 2) return false;
            return aiAvailable && Factor(w, h, true) <= MaxAiFactor;
        }

        public static string Enhance(string src, string dir, string baseName, string ext, int q, int mode, Action<double> progress, Action<string> note)
        {
            Init();
            return EnhanceRun(src, dir, baseName, ext, q, mode, progress, note);
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static string EnhanceRun(string src, string dir, string baseName, string ext, int q, int mode, Action<double> progress, Action<string> note)
        {
            if (!EnhanceTargets.Contains(ext)) throw new ArgumentException("amélioration IA possible uniquement vers JPG, PNG, WEBP, BMP ou TIFF");
            string why;
            bool ai = Upscaler.Available(out why);
            var tmp = Path.Combine(Path.GetTempPath(), "Convertisseur-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            string dst = null;
            try
            {
                using (var img = new MagickImage(Bytes(src), Read(src)))
                {
                    img.AutoOrient();
                    uint w = img.Width, h = img.Height;
                    bool uhd = ChooseUhd(mode, w, h, ai);
                    double f = Factor(w, h, uhd);
                    if (f <= 1.05) throw new AlreadyLargeException("déjà en " + (uhd ? "4K" : "1080p") + " ou plus (" + w + "x" + h + ") : rien à agrandir");
                    if (!ai) note("IA indisponible (" + why + ") : agrandissement classique.");
                    else if (mode == 0 && !uhd) note("image très petite (" + w + "x" + h + ") : 1080p au lieu du 4K pour rester net.");

                    MagickImage big = null;
                    try
                    {
                        if (ai)
                        {
                            var inPng = Path.Combine(tmp, "in.png"); var outPng = Path.Combine(tmp, "out.png");
                            img.Write(inPng, MagickFormat.Png);
                            string err;
                            if (Upscaler.Run(inPng, outPng, 0, v => progress(0.05 + 0.85 * v), out err) || Upscaler.Run(inPng, outPng, 64, v => progress(0.05 + 0.85 * v), out err))
                                big = new MagickImage(outPng, new MagickReadSettings { Format = MagickFormat.Png });
                            else
                            {
                                note("l'IA a échoué (" + err + ") : agrandissement classique en 1080p.");
                                ai = false; uhd = false; f = Factor(w, h, false);
                                if (f <= 1.05) throw new AlreadyLargeException("déjà en 1080p ou plus : rien à agrandir");
                            }
                        }
                        if (big == null)
                        {
                            big = (MagickImage)img.Clone();
                            big.FilterType = FilterType.Lanczos;
                        }
                        // mise au cadre exact : 4K ou 1080p, proportions conservées
                        uint tw = (uint)Math.Round(w * f), th = (uint)Math.Round(h * f);
                        big.Resize(new MagickGeometry(tw, th) { IgnoreAspectRatio = true });
                        if (!ai) big.UnsharpMask(0, 1.0, 0.7, 0.02);       // netteté légère après agrandissement classique
                        Prepare(big, ext, q);
                        dst = Formats.FreeName(dir, baseName + (ai ? " (IA " : " (agrandie ") + (uhd ? "4K)" : "1080p)"), ext);
                        big.Write(dst, FormatOf(ext));
                        note((ai ? "IA Real-ESRGAN" : "agrandissement classique") + " : " + w + "x" + h + " -> " + big.Width + "x" + big.Height);
                    }
                    finally { if (big != null) big.Dispose(); }
                }
                progress(1);
                return dst;
            }
            catch { if (dst != null) Media.Cleanup(dst); throw; }
            finally { try { Directory.Delete(tmp, true); } catch { } }
        }

        // plusieurs images -> un seul PDF (une page par image, dans l'ordre de la liste)
        public static void MergeToPdf(IList<string> srcs, string dst, int q)
        {
            Init();
            Merge(srcs, dst, q);
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static void Merge(IList<string> srcs, string dst, int q)
        {
            try
            {
                using (var c = new MagickImageCollection())
                {
                    foreach (var s in srcs)
                    {
                        var img = new MagickImage(Bytes(s), Read(s));
                        Prepare(img, "pdf", q);
                        c.Add(img);
                    }
                    c.Write(dst, MagickFormat.Pdf);
                }
            }
            catch { Media.Cleanup(dst); throw; }
        }
    }

    // ===================================================================== Moteur IA : upscayl-bin (Real-ESRGAN, ncnn + Vulkan)
    static class Upscaler
    {
        public static string Exe = Path.Combine(Engines.Dir, "ia", "upscayl-bin.exe");
        public static string Models = Path.Combine(Engines.Dir, "ia", "models");
        public const string Model = "realesrgan-x4plus";          // modèle photo (x4)
        static readonly Regex Pct = new Regex(@"(\d+(?:[.,]\d+)?)\s*%", RegexOptions.Compiled);

        // la carte graphique doit fournir Vulkan (pilotes Intel / AMD / NVIDIA installent vulkan-1.dll dans System32)
        public static bool Available(out string why)
        {
            why = null;
            if (!File.Exists(Exe)) { why = "moteur IA absent"; return false; }
            if (!File.Exists(Path.Combine(Models, Model + ".bin")) || !File.Exists(Path.Combine(Models, Model + ".param"))) { why = "modèle IA absent"; return false; }
            if (Environment.OSVersion.Platform == PlatformID.Win32NT && !File.Exists(Path.Combine(Environment.SystemDirectory, "vulkan-1.dll")))
            { why = "pilote graphique sans Vulkan"; return false; }
            return true;
        }

        // tile = 0 : taille automatique ; 64 : petits morceaux (moins de mémoire graphique, plus lent)
        public static bool Run(string inPng, string outPng, int tile, Action<double> progress, out string err)
        {
            Media.Cleanup(outPng);
            var args = "-i \"" + inPng + "\" -o \"" + outPng + "\" -m \"" + Models + "\" -n " + Model + " -s 4 -f png -t " + tile;
            string output;
            int code = Proc.Run(Exe, args, 20 * 60 * 1000, Encoding.UTF8, line =>
            {
                var m = Pct.Match(line);
                double v;
                if (m.Success && double.TryParse(m.Groups[1].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out v)) progress(Math.Min(1, v / 100));
            }, out output);
            if (code == 0 && File.Exists(outPng) && new FileInfo(outPng).Length > 0) { err = null; return true; }
            var o = output ?? "";
            err = o.Contains("vkCreateInstance") || o.Contains("invalid gpu") || o.Contains("no gpu") ? "aucune carte graphique Vulkan utilisable"
                : o.Contains("vkAllocateMemory") || o.Contains("out of memory") ? "mémoire graphique insuffisante"
                : code == -1 ? "délai dépassé" : "code " + code;
            return false;
        }
    }

    // ===================================================================== PDF -> images : PDFium
    static class PdfRender
    {
        [DllImport("pdfium.dll")] static extern void FPDF_InitLibrary();
        [DllImport("pdfium.dll")] static extern IntPtr FPDF_LoadMemDocument(IntPtr data, int size, [MarshalAs(UnmanagedType.LPStr)] string password);
        [DllImport("pdfium.dll")] static extern void FPDF_CloseDocument(IntPtr doc);
        [DllImport("pdfium.dll")] static extern uint FPDF_GetLastError();
        [DllImport("pdfium.dll")] static extern int FPDF_GetPageCount(IntPtr doc);
        [DllImport("pdfium.dll")] static extern IntPtr FPDF_LoadPage(IntPtr doc, int index);
        [DllImport("pdfium.dll")] static extern void FPDF_ClosePage(IntPtr page);
        [DllImport("pdfium.dll")] static extern double FPDF_GetPageWidth(IntPtr page);
        [DllImport("pdfium.dll")] static extern double FPDF_GetPageHeight(IntPtr page);
        [DllImport("pdfium.dll")] static extern IntPtr FPDFBitmap_Create(int w, int h, int alpha);
        [DllImport("pdfium.dll")] static extern void FPDFBitmap_FillRect(IntPtr bmp, int l, int t, int w, int h, uint color);
        [DllImport("pdfium.dll")] static extern IntPtr FPDFBitmap_GetBuffer(IntPtr bmp);
        [DllImport("pdfium.dll")] static extern int FPDFBitmap_GetStride(IntPtr bmp);
        [DllImport("pdfium.dll")] static extern void FPDFBitmap_Destroy(IntPtr bmp);
        [DllImport("pdfium.dll")] static extern void FPDF_RenderPageBitmap(IntPtr bmp, IntPtr page, int x, int y, int w, int h, int rotate, int flags);

        const int FPDF_ANNOT = 0x01, FPDF_PRINTING = 0x800;
        const int MaxSide = 12000;                          // garde-fou mémoire (page géante)
        static bool init;
        static readonly object Lock = new object();        // PDFium n'est pas thread-safe

        public static List<string> Convert(string src, string dir, string baseName, string ext, int q, Action<double> progress, CancellationToken tok)
        {
            Engines.LoadNative("pdfium.dll");
            int dpi = q == 0 ? 100 : q == 2 ? 220 : 150;
            var outs = new List<string>();
            var bytes = File.ReadAllBytes(src);
            lock (Lock)
            {
                if (!init) { FPDF_InitLibrary(); init = true; }
                var h = GCHandle.Alloc(bytes, GCHandleType.Pinned);
                IntPtr doc = IntPtr.Zero;
                try
                {
                    doc = FPDF_LoadMemDocument(h.AddrOfPinnedObject(), bytes.Length, null);
                    if (doc == IntPtr.Zero)
                    {
                        var err = FPDF_GetLastError();
                        throw new InvalidOperationException(err == 4 ? "PDF protégé par mot de passe" : err == 3 ? "PDF endommagé ou illisible" : "PDF illisible (code " + err + ")");
                    }
                    int n = FPDF_GetPageCount(doc);
                    string pad = n >= 1000 ? "D4" : "D3";
                    for (int i = 0; i < n; i++)
                    {
                        tok.ThrowIfCancellationRequested();
                        var page = FPDF_LoadPage(doc, i);
                        if (page == IntPtr.Zero) throw new InvalidOperationException("page " + (i + 1) + " illisible");
                        try
                        {
                            int w = Math.Max(1, (int)Math.Round(FPDF_GetPageWidth(page) / 72.0 * dpi));
                            int hh = Math.Max(1, (int)Math.Round(FPDF_GetPageHeight(page) / 72.0 * dpi));
                            if (w > MaxSide || hh > MaxSide) { double k = (double)MaxSide / Math.Max(w, hh); w = (int)(w * k); hh = (int)(hh * k); }
                            var bmp = FPDFBitmap_Create(w, hh, 0);
                            if (bmp == IntPtr.Zero) throw new OutOfMemoryException("mémoire insuffisante pour la page " + (i + 1));
                            try
                            {
                                FPDFBitmap_FillRect(bmp, 0, 0, w, hh, 0xFFFFFFFF);
                                FPDF_RenderPageBitmap(bmp, page, 0, 0, w, hh, 0, FPDF_ANNOT | FPDF_PRINTING);
                                var dst = Formats.FreeName(dir, n == 1 ? baseName : baseName + "_p" + (i + 1).ToString(pad), ext);
                                using (var gdi = new Bitmap(w, hh, FPDFBitmap_GetStride(bmp), PixelFormat.Format32bppRgb, FPDFBitmap_GetBuffer(bmp)))
                                    SaveImage(gdi, dst, ext, q, dpi);
                                outs.Add(dst);
                            }
                            finally { FPDFBitmap_Destroy(bmp); }
                        }
                        finally { FPDF_ClosePage(page); }
                        progress((i + 1.0) / n);
                    }
                }
                finally
                {
                    if (doc != IntPtr.Zero) FPDF_CloseDocument(doc);
                    h.Free();
                }
            }
            return outs;
        }

        static void SaveImage(Bitmap b, string dst, string ext, int q, int dpi)
        {
            b.SetResolution(dpi, dpi);
            if (ext == "png") { b.Save(dst, ImageFormat.Png); return; }
            var codec = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
            using (var rgb = new Bitmap(b.Width, b.Height, PixelFormat.Format24bppRgb))   // JPEG : copie 24 bits
            using (var ep = new EncoderParameters(1))
            {
                rgb.SetResolution(dpi, dpi);
                using (var g = Graphics.FromImage(rgb)) g.DrawImageUnscaled(b, 0, 0);
                ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, (long)(q == 0 ? 72 : q == 2 ? 95 : 88));
                rgb.Save(dst, codec, ep);
            }
        }
    }

    // ===================================================================== Documents : Microsoft Office (liaison tardive, aucune référence Office à la compilation)
    // Toujours appelé depuis un thread STA. Une instance de Word / Excel / PowerPoint est réutilisée pour tout le lot.
    sealed class Office : IDisposable
    {
        object word, excel, ppt;
        static readonly object M = Type.Missing;
        const int msoAutomationSecurityForceDisable = 3;   // macros jamais exécutées à l'ouverture
        const string NoPass = "\u0001alexb-nopass";         // faux mot de passe : un fichier protégé échoue au lieu d'afficher une invite

        static object Get(object o, string p) { return o.GetType().InvokeMember(p, BindingFlags.GetProperty, null, o, null); }
        static void Set(object o, string p, object v) { o.GetType().InvokeMember(p, BindingFlags.SetProperty, null, o, new[] { v }); }
        static object Call(object o, string m, params object[] a) { return o.GetType().InvokeMember(m, BindingFlags.InvokeMethod, null, o, a); }
        static void Release(object o) { try { if (o != null && Marshal.IsComObject(o)) Marshal.FinalReleaseComObject(o); } catch { } }

        static object Start(string progId, string name)
        {
            var t = Type.GetTypeFromProgID(progId);
            if (t == null) throw new InvalidOperationException(name + " n'est pas installé sur ce PC (Microsoft Office requis pour ce format).");
            return Activator.CreateInstance(t);
        }

        object Word
        {
            get
            {
                if (word != null) return word;
                word = Start("Word.Application", "Microsoft Word");
                Set(word, "Visible", false);
                Set(word, "DisplayAlerts", 0);                           // wdAlertsNone
                try { Set(word, "AutomationSecurity", msoAutomationSecurityForceDisable); } catch { }
                // PDF -> Word : supprime la fenêtre « Word va convertir votre PDF » (HKCU, sans droits admin)
                try
                {
                    var v = (string)Get(word, "Version");
                    using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Office\" + v + @"\Word\Options"))
                        if (k != null) k.SetValue("DisableConvertPdfWarning", 1, RegistryValueKind.DWord);
                }
                catch { }
                return word;
            }
        }

        object Excel
        {
            get
            {
                if (excel != null) return excel;
                excel = Start("Excel.Application", "Microsoft Excel");
                Set(excel, "Visible", false);
                Set(excel, "DisplayAlerts", false);
                Set(excel, "ScreenUpdating", false);
                try { Set(excel, "AutomationSecurity", msoAutomationSecurityForceDisable); } catch { }
                return excel;
            }
        }

        object PowerPoint
        {
            get
            {
                if (ppt != null) return ppt;
                ppt = Start("PowerPoint.Application", "Microsoft PowerPoint");
                try { Set(ppt, "DisplayAlerts", 1); } catch { }            // ppAlertsNone
                try { Set(ppt, "AutomationSecurity", msoAutomationSecurityForceDisable); } catch { }
                return ppt;
            }
        }

        public void Convert(Kind k, string src, string dst, string ext)
        {
            try
            {
                if (k == Kind.Word || k == Kind.Pdf) WordConvert(src, dst, ext);
                else if (k == Kind.Excel) ExcelConvert(src, dst, ext);
                else PptConvert(src, dst, ext);
            }
            catch (TargetInvocationException ex)
            {
                Media.Cleanup(dst);
                var inner = ex.InnerException ?? ex;
                var msg = inner.Message;
                if (msg.IndexOf("password", StringComparison.OrdinalIgnoreCase) >= 0 || msg.IndexOf("mot de passe", StringComparison.OrdinalIgnoreCase) >= 0)
                    msg = "document protégé par mot de passe";
                throw new InvalidOperationException("Office : " + msg, inner);
            }
            catch { Media.Cleanup(dst); throw; }
        }

        void WordConvert(string src, string dst, string ext)
        {
            var docs = Get(Word, "Documents");
            object doc = null;
            try
            {
                // Open(FileName, ConfirmConversions, ReadOnly, AddToRecentFiles, PasswordDocument, PasswordTemplate, Revert,
                //      WritePasswordDocument, WritePasswordTemplate, Format, Encoding, Visible, OpenAndRepair, DocumentDirection, NoEncodingDialog)
                doc = Call(docs, "Open", src, false, true, false, NoPass, NoPass, M, M, M, M, M, false, M, M, true);
                if (ext == "pdf")
                {
                    Call(doc, "ExportAsFixedFormat", dst, 17);                   // wdExportFormatPDF
                    return;
                }
                int fmt;
                switch (ext)
                {
                    case "docx": fmt = 16; break;                                // wdFormatDocumentDefault
                    case "doc": fmt = 0; break;                                  // wdFormatDocument97
                    case "odt": fmt = 23; break;                                 // wdFormatOpenDocumentText
                    case "rtf": fmt = 6; break;                                  // wdFormatRTF
                    case "txt": fmt = 2; break;                                  // wdFormatText (+ Encoding UTF-8)
                    default: throw new ArgumentException("Format Word non géré : " + ext);
                }
                // SaveAs2(FileName, FileFormat, LockComments, Password, AddToRecentFiles, WritePassword, ReadOnlyRecommended,
                //         EmbedTrueTypeFonts, SaveNativePictureFormat, SaveFormsData, SaveAsAOCELetter, Encoding)
                if (ext == "txt") Call(doc, "SaveAs2", dst, fmt, M, M, false, M, M, M, M, M, M, 65001);
                else Call(doc, "SaveAs2", dst, fmt, M, M, false);
            }
            finally
            {
                if (doc != null) { try { Call(doc, "Close", 0); } catch { } Release(doc); }   // wdDoNotSaveChanges
                Release(docs);
            }
        }

        void ExcelConvert(string src, string dst, string ext)
        {
            var books = Get(Excel, "Workbooks");
            object wb = null;
            try
            {
                // Open(Filename, UpdateLinks, ReadOnly, Format, Password, WriteResPassword, IgnoreReadOnlyRecommended, Origin,
                //      Delimiter, Editable, Notify, Converter, AddToMru, Local)
                wb = Call(books, "Open", src, 0, true, M, NoPass, NoPass, true, M, M, false, false, M, false, true);
                if (ext == "pdf") { Call(wb, "ExportAsFixedFormat", 0, dst); return; }  // xlTypePDF
                int fmt;
                switch (ext)
                {
                    case "xlsx": fmt = 51; break;                                // xlOpenXMLWorkbook
                    case "xls": fmt = 56; break;                                 // xlExcel8
                    case "ods": fmt = 60; break;                                 // xlOpenDocumentSpreadsheet
                    case "csv": fmt = 62; break;                                 // xlCSVUTF8 (feuille active)
                    default: throw new ArgumentException("Format Excel non géré : " + ext);
                }
                // SaveAs(Filename, FileFormat, Password, WriteResPassword, ReadOnlyRecommended, CreateBackup, AccessMode,
                //        ConflictResolution, AddToMru, TextCodepage, TextVisualLayout, Local) ; Local = séparateur « ; » français
                Call(wb, "SaveAs", dst, fmt, M, M, false, false, 1, M, false, M, M, true);
            }
            finally
            {
                if (wb != null) { try { Call(wb, "Close", false); } catch { } Release(wb); }
                Release(books);
            }
        }

        void PptConvert(string src, string dst, string ext)
        {
            var pres = Get(PowerPoint, "Presentations");
            object p = null;
            try
            {
                // Open(FileName, ReadOnly, Untitled, WithWindow) : msoTrue = -1, msoFalse = 0
                p = Call(pres, "Open", src, -1, 0, 0);
                int fmt;
                switch (ext)
                {
                    case "pdf": fmt = 32; break;                                 // ppSaveAsPDF
                    case "pptx": fmt = 24; break;                                // ppSaveAsOpenXMLPresentation
                    case "ppt": fmt = 1; break;                                  // ppSaveAsPresentation
                    case "odp": fmt = 35; break;                                 // ppSaveAsOpenDocumentPresentation
                    default: throw new ArgumentException("Format PowerPoint non géré : " + ext);
                }
                Call(p, "SaveAs", dst, fmt);
            }
            finally
            {
                if (p != null) { try { Call(p, "Close"); } catch { } Release(p); }
                Release(pres);
            }
        }

        public void Dispose()
        {
            if (word != null) { try { Call(word, "Quit", 0); } catch { } Release(word); word = null; }
            if (excel != null) { try { Call(excel, "Quit"); } catch { } Release(excel); excel = null; }
            if (ppt != null) { try { Call(ppt, "Quit"); } catch { } Release(ppt); ppt = null; }
            GC.Collect(); GC.WaitForPendingFinalizers();
        }
    }
}
