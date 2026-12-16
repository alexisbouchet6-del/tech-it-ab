// Test réel du Convertisseur sous Windows (CI) : vrais moteurs Windows (ffmpeg.exe, Magick.Native, pdfium.dll, upscayl-bin.exe)
// Aucun outil externe : les fichiers d'exemple sont générés par FFmpeg et System.Drawing, les résultats relus par GDI+.
// Microsoft Office n'est pas présent sur les machines GitHub : les conversions Word / Excel / PowerPoint ne sont pas testées ici.
// Développé by alex.b

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using AlexB;

namespace Convertisseur
{
    static class Smoke
    {
        static int ok, ko;
        static void Check(bool cond, string name, string detail = "")
        {
            if (cond) { ok++; Console.WriteLine("[OK] " + name + (detail.Length > 0 ? " — " + detail : "")); }
            else { ko++; Console.WriteLine("[KO] " + name + (detail.Length > 0 ? " — " + detail : "")); }
        }

        static bool NonEmpty(string f) { return File.Exists(f) && new FileInfo(f).Length > 0; }

        static string Dim(string f)
        {
            try { using (var img = Image.FromFile(f)) return img.Width + "x" + img.Height; } catch (Exception ex) { return "illisible : " + ex.Message; }
        }

        static void Try(string name, Func<string> test)
        {
            try { var d = test(); Check(d == null || !d.StartsWith("KO:"), name, d == null ? "" : d.StartsWith("KO:") ? d.Substring(3) : d); }
            catch (Exception ex) { Check(false, name, ex.GetType().Name + " : " + ex.Message); }
        }

        static int Main()
        {
            Console.OutputEncoding = Encoding.UTF8;
            AppInfo.Name = "Convertisseur"; AppInfo.Id = "ConvertisseurSmoke"; AppInfo.Version = "test";
            Engines.HookAssemblies();
            return Run();
        }

        // séparé de Main : les types Magick.NET ne sont résolus qu'après l'installation du résolveur d'assemblies
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static int Run()
        {
            var dir = Path.Combine(Path.GetTempPath(), "conv-smoke-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            Console.WriteLine("Moteurs : " + Engines.Dir + (Engines.Missing() == null ? " (complets)" : " — manquants : " + Engines.Missing()));
            Check(Engines.Missing() == null, "Moteurs présents dans engines\\");

            // ---- FFmpeg (ffmpeg.exe Windows)
            var clip = Path.Combine(dir, "clip.mp4");
            string o;
            int code = Proc.Run(Engines.FFmpeg, "-hide_banner -nostdin -y -f lavfi -i testsrc=duration=2:size=320x240:rate=25 -f lavfi -i sine=frequency=440:duration=2 -c:v libx264 -pix_fmt yuv420p -c:a aac -shortest \"" + clip + "\"", 120000, Encoding.UTF8, null, out o);
            Check(code == 0 && NonEmpty(clip), "FFmpeg : génération d'une vidéo de test (libx264 + AAC)");
            foreach (var e in new[] { "mp3", "wav", "m4a", "webm", "avi", "wmv", "mkv", "gif" })
            {
                var ext = e;
                Try("FFmpeg : MP4 -> " + ext.ToUpperInvariant(), () =>
                {
                    var dst = Formats.FreeName(dir, "clip", ext); double last = 0;
                    Media.Convert(clip, dst, ext, 1, v => last = v);
                    return NonEmpty(dst) && last > 0.5 ? Fmt.Size(new FileInfo(dst).Length) : "KO:fichier vide ou progression " + last;
                });
            }
            var wav = Path.Combine(dir, "clip.wav");
            foreach (var e in new[] { "flac", "opus", "ogg", "wma" })
            {
                var ext = e;
                Try("FFmpeg : WAV -> " + ext.ToUpperInvariant(), () => { var dst = Formats.FreeName(dir, "son", ext); Media.Convert(wav, dst, ext, 2, v => { }); return NonEmpty(dst) ? null : "KO:vide"; });
            }
            var weird = Path.Combine(dir, "l'été & co (1) é.wav"); File.Copy(wav, weird);
            Try("FFmpeg : nom avec accents, apostrophe, & et parenthèses", () => { var dst = Formats.FreeName(dir, "l'été & co (1) é", "mp3"); Media.Convert(weird, dst, "mp3", 1, v => { }); return NonEmpty(dst) ? null : "KO:vide"; });

            // ---- Images (Magick.Native Windows)
            var png = Path.Combine(dir, "logo.png");
            using (var b = new Bitmap(160, 90, PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(b))
                {
                    g.Clear(Color.Transparent);
                    using (var br = new LinearGradientBrush(new Rectangle(0, 0, 160, 90), Color.Cyan, Color.Magenta, 30f)) g.FillEllipse(br, 10, 5, 140, 80);
                    g.DrawString("alex.b", new Font("Arial", 14f, FontStyle.Bold), Brushes.Black, 40, 32);
                }
                b.Save(png, ImageFormat.Png);
            }
            foreach (var e in new[] { "jpg", "webp", "bmp", "gif", "tiff", "ico", "pdf" })
            {
                var ext = e;
                Try("Images : PNG -> " + ext.ToUpperInvariant(), () =>
                {
                    var dst = Formats.FreeName(dir, "logo", ext); Images.Convert(png, dst, ext, 1);
                    if (!NonEmpty(dst)) return "KO:vide";
                    return ext == "jpg" || ext == "bmp" || ext == "gif" || ext == "tiff" ? Dim(dst) : Fmt.Size(new FileInfo(dst).Length);
                });
            }
            var jpg = Path.Combine(dir, "logo.jpg");
            Try("Images : JPG relu par Windows (GDI+) en 160x90", () => { var d = Dim(jpg); return d == "160x90" ? d : "KO:" + d; });
            var vide = Path.Combine(dir, "vide.jpg"); File.WriteAllBytes(vide, new byte[0]);
            Try("Images : fichier de 0 octet -> message clair", () =>
            {
                try { Images.Convert(vide, Path.Combine(dir, "vide.png"), "png", 1); return "KO:aucune erreur"; }
                catch (InvalidOperationException ex) { return ex.Message.Contains("0 octet") ? null : "KO:" + ex.Message; }
            });
            var piege = Path.Combine(dir, "piege.png"); File.WriteAllText(piege, "<svg xmlns='http://www.w3.org/2000/svg'><image href='file:///C:/Windows/win.ini'/></svg>");
            Try("Images : SVG déguisé en .png refusé", () =>
            {
                try { Images.Convert(piege, Path.Combine(dir, "piege.jpg"), "jpg", 1); return "KO:converti"; }
                catch (Exception) { return File.Exists(Path.Combine(dir, "piege.jpg")) ? "KO:fichier produit" : null; }
            });

            // ---- PDF : images -> PDF (Magick) puis PDF -> PNG (pdfium.dll Windows)
            var pdf = Path.Combine(dir, "fusion.pdf");
            Try("Images : 2 images -> 1 PDF", () => { Images.MergeToPdf(new List<string> { png, jpg }, pdf, 1); return NonEmpty(pdf) ? Fmt.Size(new FileInfo(pdf).Length) : "KO:vide"; });
            Try("PDFium : PDF 2 pages -> 2 PNG", () =>
            {
                var outs = PdfRender.Convert(pdf, dir, "fusion", "png", 1, v => { }, CancellationToken.None);
                return outs.Count == 2 && outs.All(NonEmpty) ? string.Join(", ", outs.Select(Path.GetFileName)) + " " + Dim(outs[0]) : "KO:" + outs.Count + " page(s)";
            });
            Try("PDFium : PDF -> JPG", () => { var outs = PdfRender.Convert(pdf, dir, "fusionj", "jpg", 0, v => { }, CancellationToken.None); return outs.Count == 2 ? Dim(outs[0]) : "KO:" + outs.Count; });

            // ---- Amélioration IA : la machine GitHub n'a pas de carte graphique ; le repli doit fonctionner
            string why;
            bool ai = Upscaler.Available(out why);
            Console.WriteLine("IA disponible sur cette machine : " + (ai ? "oui" : "non (" + why + ")"));
            Check(File.Exists(Upscaler.Exe) && new FileInfo(Upscaler.Exe).Length > 1000000, "IA : upscayl-bin.exe et modèle présents", Upscaler.Exe);
            Try("IA : agrandissement 1080p (IA si Vulkan disponible, sinon repli classique)", () =>
            {
                var notes = new List<string>();
                var r = Images.Enhance(png, dir, "logo", "jpg", 1, 2, v => { }, notes.Add);
                var d = Dim(r);
                return d == "1920x1080" ? Path.GetFileName(r) + " " + d + " | " + string.Join(" | ", notes) : "KO:" + d + " " + string.Join(" | ", notes);
            });
            if (ai)
            {
                string err; var outPng = Path.Combine(dir, "ia.png");
                bool run = Upscaler.Run(png, outPng, 0, v => { }, out err);
                Console.WriteLine("Moteur IA lancé directement : " + (run ? "OK " + Dim(outPng) : "échec (" + err + ") — normal sans carte graphique"));
            }

            // ---- Office : absent des machines GitHub
            Console.WriteLine("Office : " + (Type.GetTypeFromProgID("Word.Application") == null ? "absent de cette machine, non testé" : "présent"));

            try { Directory.Delete(dir, true); } catch { }
            Console.WriteLine();
            Console.WriteLine("Résultat Convertisseur (Windows) : " + ok + " OK, " + ko + " KO");
            return ko == 0 ? 0 : 1;
        }
    }
}
