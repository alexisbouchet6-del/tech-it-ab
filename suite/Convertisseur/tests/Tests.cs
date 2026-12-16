// Banc de tests du Convertisseur (Mono / Linux, moteurs Linux équivalents) - Développé by alex.b
// Couvre : table des formats, noms de sortie, FFmpeg (chaque format audio / vidéo), Magick.NET (images), PDFium (PDF -> images).
// Non couvert ici : Microsoft Office (Word / Excel / PowerPoint), uniquement testable sous Windows avec Office installé.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using AlexB;

namespace Convertisseur
{
    static class Tests
    {
        static int ok, ko;
        static void Check(bool cond, string name, string detail = "")
        {
            if (cond) { ok++; Console.WriteLine("[OK] " + name); }
            else { ko++; Console.WriteLine("[KO] " + name + (detail.Length > 0 ? " — " + detail : "")); }
        }

        static string Probe(string file)
        {
            var psi = new ProcessStartInfo("ffprobe", "-v error -show_entries stream=codec_name,codec_type -of csv=p=0 \"" + file + "\"") { UseShellExecute = false, RedirectStandardOutput = true };
            using (var p = Process.Start(psi)) { var o = p.StandardOutput.ReadToEnd(); p.WaitForExit(); return o.Replace("\n", " ").Trim(); }
        }

        static int Main(string[] args)
        {
            var data = args[0];                     // dossier des fichiers d'exemple
            var mode = args.Length > 1 ? args[1] : "medias";   // « pdf » : PDFium seul (processus séparé, voir plus bas)
            var outDir = Path.Combine(data, "out");
            if (Directory.Exists(outDir)) Directory.Delete(outDir, true);
            Directory.CreateDirectory(outDir);
            AppInfo.Id = "ConvertisseurTests";

            // ---- formats
            Kind k;
            Check(Formats.TryKind("a/B.JPEG", out k) && k == Kind.Image && Formats.Ext("x.JPEG") == "jpg", "Formats : JPEG reconnu et normalisé en jpg");
            Check(!Formats.TryKind("x.exe", out k), "Formats : .exe refusé");
            Check(Formats.TryKind("x.mkv", out k) && k == Kind.Video && Formats.CanConvert(k, "mp3"), "Formats : vidéo -> MP3 autorisé");
            Check(!Formats.CanConvert(Kind.Audio, "mp4"), "Formats : audio -> MP4 refusé");
            var t = Formats.TargetsFor(new[] { Kind.Video, Kind.Audio });
            Check(t.First().Ext == "mp3" && t.Select(x => x.Ext).Distinct().Count() == t.Count, "Formats : union sans doublon, audio d'abord");
            File.WriteAllText(Path.Combine(outDir, "dup.txt"), "x");
            Check(Path.GetFileName(Formats.FreeName(outDir, "dup", "txt")) == "dup (2).txt", "Nom de sortie : jamais d'écrasement -> « (2) »");

            if (mode != "pdf")
            {
            // ---- FFmpeg
            var vid = Path.Combine(data, "clip.mp4"); var wav = Path.Combine(data, "son.wav");
            foreach (var e in Formats.Outputs[Kind.Video])
            {
                var dst = Formats.FreeName(outDir, "clip", e); double last = 0;
                try
                {
                    Media.Convert(vid, dst, e, 1, v => last = v);
                    var pr = Probe(dst);
                    bool video = e == "mp4" || e == "mkv" || e == "avi" || e == "mov" || e == "webm" || e == "wmv";
                    bool good = File.Exists(dst) && new FileInfo(dst).Length > 0 && (video ? pr.Contains("video") && pr.Contains("audio") : e == "gif" ? pr.Contains("gif") : pr.Contains("audio") && !pr.Contains("video"));
                    Check(good && last > 0.5, "FFmpeg : vidéo -> " + e.ToUpperInvariant(), pr + " progression=" + last.ToString("0.00"));
                }
                catch (Exception ex) { Check(false, "FFmpeg : vidéo -> " + e.ToUpperInvariant(), ex.Message); }
            }
            foreach (var e in Formats.Outputs[Kind.Audio].Where(x => x != "wav"))
            {
                var dst = Formats.FreeName(outDir, "son", e);
                try { Media.Convert(wav, dst, e, 2, v => { }); var pr = Probe(dst); Check(pr.Contains("audio"), "FFmpeg : WAV -> " + e.ToUpperInvariant() + " (qualité haute)", pr); }
                catch (Exception ex) { Check(false, "FFmpeg : WAV -> " + e.ToUpperInvariant(), ex.Message); }
            }
            foreach (int q in new[] { 0, 2 })
            {
                var dst = Formats.FreeName(outDir, "clipq" + q, "mp4");
                try { Media.Convert(vid, dst, "mp4", q, v => { }); Check(File.Exists(dst), "FFmpeg : MP4 qualité " + q); }
                catch (Exception ex) { Check(false, "FFmpeg : MP4 qualité " + q, ex.Message); }
            }
            var fake = Path.Combine(data, "faux.mp3"); File.WriteAllText(fake, "pas du son");
            try { Media.Convert(fake, Path.Combine(outDir, "faux.wav"), "wav", 1, v => { }); Check(false, "FFmpeg : fichier corrompu -> erreur claire", "aucune erreur"); }
            catch (Exception ex) { Check(ex.Message.Contains("illisible") && !File.Exists(Path.Combine(outDir, "faux.wav")), "FFmpeg : fichier corrompu -> erreur claire, pas de fichier partiel", ex.Message); }
            var weird = Path.Combine(data, "l'été & co (1).wav"); File.Copy(wav, weird, true);
            try { var d = Formats.FreeName(outDir, "l'été & co (1)", "mp3"); Media.Convert(weird, d, "mp3", 1, v => { }); Check(File.Exists(d), "FFmpeg : nom avec apostrophe, accents, & et parenthèses"); }
            catch (Exception ex) { Check(false, "FFmpeg : nom spécial", ex.Message); }
            // annulation
            using (var cts = new CancellationTokenSource())
            {
                Proc.Token = () => cts.Token; cts.Cancel();
                try { Media.Convert(vid, Path.Combine(outDir, "annule.mp4"), "mp4", 1, v => { }); Check(false, "FFmpeg : annulation"); }
                catch (OperationCanceledException) { Check(true, "FFmpeg : annulation -> OperationCanceledException"); }
                Proc.Token = null;
            }

            // ---- images (Magick.NET)
            var photo = Path.Combine(data, "photo.jpg"); var big = Path.Combine(data, "grande.jpg"); var logo = Path.Combine(data, "logo.png"); var anim = Path.Combine(data, "anim.gif");
            foreach (var e in Formats.Outputs[Kind.Image])
            {
                var dst = Formats.FreeName(outDir, "photo", e);
                try { Images.Convert(photo, dst, e, 1); Check(File.Exists(dst) && new FileInfo(dst).Length > 0, "Images : JPG -> " + e.ToUpperInvariant()); }
                catch (Exception ex) { Check(false, "Images : JPG -> " + e.ToUpperInvariant(), ex.ToString().Split('\n')[0]); }
            }
            try
            {
                var d = Formats.FreeName(outDir, "logo", "jpg"); Images.Convert(logo, d, "jpg", 1);
                var px = Run("convert", "\"" + d + "\" -format \"%[pixel:p{0,0}]\" info:");
                Check(px.Contains("255,255,255") || px.Contains("white"), "Images : PNG transparent -> JPG sur fond blanc", px);
                var i = Formats.FreeName(outDir, "logo", "ico"); Images.Convert(logo, i, "ico", 1);
                var n = Run("identify", "\"" + i + "\"").Trim().Split('\n').Length;
                Check(n >= 6, "Images : PNG -> ICO multi-tailles", n + " tailles");
                var w = Formats.FreeName(outDir, "anim", "webp"); Images.Convert(anim, w, "webp", 1);
                var frames = Run("webpmux", "-info \"" + w + "\"");
                Check(frames.Contains("Number of frames: 3") || frames.Contains("frames: 3"), "Images : GIF animé -> WEBP animé (3 images)", frames.Split('\n')[0]);
                var rot = Formats.FreeName(outDir, "rot", "png"); Images.Convert(Path.Combine(data, "rot.jpg"), rot, "png", 1);
                var dim = Run("identify", "-format %wx%h \"" + rot + "\"");
                Check(dim.Trim() == "40x80", "Images : orientation EXIF appliquée (80x40 pivoté -> 40x80)", dim);
                var m = Formats.FreeName(outDir, "fusion", "pdf"); Images.MergeToPdf(new[] { big, logo, Path.Combine(data, "rot.jpg") }, m, 1);
                var pages = Run("pdfinfo", "\"" + m + "\"");
                var size = System.Text.RegularExpressions.Regex.Match(pages, @"Page size:\s+([\d.]+) x ([\d.]+)");
                Check(System.Text.RegularExpressions.Regex.IsMatch(pages, @"Pages:\s+3\b") && size.Success && double.Parse(size.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture) <= 842, "Images : 3 images -> 1 PDF de 3 pages, page <= A4", size.Value);
            }
            catch (Exception ex) { Check(false, "Images : cas particuliers", ex.ToString().Split('\n')[0]); }
            try { var h = Formats.FreeName(outDir, "iphone", "jpg"); Images.Convert(Path.Combine(data, "iphone.heic"), h, "jpg", 1); Check(Run("identify", "\"" + h + "\"").Contains("120x90"), "Images : HEIC (photo iPhone) -> JPG"); }
            catch (Exception ex) { Check(false, "Images : HEIC -> JPG", ex.Message); }
                // ---- amélioration par IA (moteur upscayl-bin compilé pour Linux depuis les mêmes sources, Vulkan logiciel llvmpipe)
                Check(Images.ChooseUhd(0, 854, 480, true) && Math.Abs(Images.Factor(854, 480, true) - 4.4965) < 0.01, "IA : 480p paysage, mode Auto -> 4K (x4,5)");
                Check(Images.ChooseUhd(0, 480, 854, true), "IA : 480p portrait, mode Auto -> 4K (cadre 2160x3840)");
                Check(!Images.ChooseUhd(0, 320, 240, true), "IA : 320x240, mode Auto -> 1080p (4K demanderait x9)");
                Check(!Images.ChooseUhd(0, 854, 480, false), "IA : moteur IA indisponible, mode Auto -> 1080p");
                Check(Images.ChooseUhd(1, 320, 240, true) && !Images.ChooseUhd(2, 854, 480, true), "IA : modes forcés 4K / 1080p respectés");
                if (args.Length > 2)
                {
                    Upscaler.Exe = args[2]; Upscaler.Models = args[3];
                    Run("convert", "-size 96x54 plasma:fractal -seed 3 \"" + Path.Combine(data, "mini.png") + "\"");
                    Run("convert", "-size 192x108 gradient:navy-orange \"" + Path.Combine(data, "petite.jpg") + "\"");
                    var notes = new List<string>(); double last = 0;
                    try
                    {
                        var r = Images.Enhance(Path.Combine(data, "mini.png"), outDir, "mini", "jpg", 1, 1, v => last = v, notes.Add);
                        var d = Run("identify", "-format %wx%h \"" + r + "\"").Trim();
                        Check(d == "3840x2160" && Path.GetFileName(r) == "mini (IA 4K).jpg" && last >= 0.99, "IA : 96x54 en 4K forcé -> 3840x2160, « mini (IA 4K).jpg »", d + " " + Path.GetFileName(r) + " " + string.Join(" | ", notes));
                    }
                    catch (Exception ex) { Check(false, "IA : 4K forcé", ex.Message); }
                    notes.Clear();
                    try
                    {
                        var r = Images.Enhance(Path.Combine(data, "petite.jpg"), outDir, "petite", "jpg", 1, 0, v => { }, notes.Add);
                        var d = Run("identify", "-format %wx%h \"" + r + "\"").Trim();
                        Check(d == "1920x1080" && r.EndsWith("petite (IA 1080p).jpg"), "IA : 192x108 en Auto -> IA puis 1080p (1920x1080)", d + " " + string.Join(" | ", notes));
                        var r2 = Images.Enhance(Path.Combine(data, "petite.jpg"), outDir, "petite", "jpg", 1, 0, v => { }, notes.Add);
                        Check(r2.EndsWith("petite (IA 1080p) (2).jpg"), "IA : relance -> aucun écrasement « (2) »", Path.GetFileName(r2));
                    }
                    catch (Exception ex) { Check(false, "IA : Auto 1080p", ex.Message); }
                    notes.Clear();
                    Upscaler.Exe = "/inexistant/upscayl-bin";
                    try
                    {
                        var r = Images.Enhance(Path.Combine(data, "petite.jpg"), outDir, "petite", "png", 1, 0, v => { }, notes.Add);
                        var d = Run("identify", "-format %wx%h \"" + r + "\"").Trim();
                        Check(d == "1920x1080" && r.EndsWith("petite (agrandie 1080p).png") && notes.Any(n => n.Contains("IA indisponible")), "IA absente -> agrandissement classique 1080p, signalé", d + " " + string.Join(" | ", notes));
                    }
                    catch (Exception ex) { Check(false, "IA absente -> repli classique", ex.Message); }
                    try { Images.Enhance(big, outDir, "grande", "jpg", 1, 1, v => { }, notes.Add); Check(false, "IA : image déjà en 4K refusée"); }
                    catch (InvalidOperationException ex) { Check(ex.Message.Contains("déjà en 4K"), "IA : image 4000x3000 déjà en 4K -> refus clair", ex.Message); }
                    try { Images.Enhance(photo, outDir, "photo", "gif", 1, 0, v => { }, notes.Add); Check(false, "IA : format cible GIF refusé"); }
                    catch (ArgumentException) { Check(true, "IA : format cible non pris en charge (GIF) refusé"); }
                }
            var vide = Path.Combine(data, "vide.jpg"); File.WriteAllBytes(vide, new byte[0]);
            try { Images.Convert(vide, Path.Combine(outDir, "vide.png"), "png", 1); Check(false, "Images : fichier de 0 octet -> message clair"); }
            catch (Exception ex) { Check(ex.Message.Contains("fichier vide (0 octet)") && !File.Exists(Path.Combine(outDir, "vide.png")), "Images : fichier de 0 octet -> message clair, aucun fichier produit", ex.Message); }
            var disguised = Path.Combine(data, "piege.png");
            File.WriteAllText(disguised, "<svg xmlns='http://www.w3.org/2000/svg'><image href='file:///etc/passwd'/></svg>");
            try { Images.Convert(disguised, Path.Combine(outDir, "piege.jpg"), "jpg", 1); Check(false, "Images : SVG déguisé en .png refusé", "converti !"); }
            catch (Exception ex) { Check(!File.Exists(Path.Combine(outDir, "piege.jpg")), "Images : SVG déguisé en .png refusé (décodeur imposé)", ex.GetType().Name); }

            }
            else
            {
            // ---- PDF -> images (PDFium) : AVANT Magick.NET. Sous Linux uniquement, la libjpeg embarquée par Magick.Native
            // entre en conflit de symboles avec celle de libgdiplus (« Wrong JPEG library version »). Sous Windows, chaque DLL a
            // son propre espace de symboles : ce conflit n'existe pas. Le banc lance donc PDFium dans un processus séparé.
            var pdf = Path.Combine(data, "doc.pdf");
            try
            {
                var o = PdfRender.Convert(pdf, outDir, "doc", "png", 1, v => { }, CancellationToken.None);
                Check(o.Count == 2 && o.All(File.Exists) && Path.GetFileName(o[0]) == "doc_p001.png", "PDFium : PDF 2 pages -> 2 PNG (doc_p001…)", string.Join(",", o.Select(Path.GetFileName)));
                var dim = Run("identify", "-format %wx%h \"" + o[0] + "\"");
                Check(dim.Trim() == "1240x1754", "PDFium : A4 à 150 ppp = 1240x1754", dim);
                var mean = Run("convert", "\"" + o[0] + "\" -format %[fx:mean] info:");
                double mv; Check(double.TryParse(mean.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out mv) && mv > 0.5 && mv < 0.9999, "PDFium : rendu non vide (texte noir sur fond blanc)", mean);
                var j = PdfRender.Convert(pdf, outDir, "doc", "jpg", 0, v => { }, CancellationToken.None);
                Check(j.Count == 2, "PDFium : PDF -> JPG qualité compacte");
            }
            catch (Exception ex) { Check(false, "PDFium : PDF -> PNG", ex.ToString().Split('\n')[0]); }
            var badPdf = Path.Combine(data, "casse.pdf"); File.WriteAllText(badPdf, "%PDF-1.4 cassé");
            try { PdfRender.Convert(badPdf, outDir, "casse", "png", 1, v => { }, CancellationToken.None); Check(false, "PDFium : PDF endommagé -> erreur claire"); }
            catch (Exception ex) { Check(ex.Message.Contains("PDF"), "PDFium : PDF endommagé -> erreur claire", ex.Message); }

            }
            Console.WriteLine();
            Console.WriteLine("Résultat : " + ok + " OK, " + ko + " KO");
            return ko == 0 ? 0 : 1;
        }

        static string Run(string exe, string args)
        {
            var psi = new ProcessStartInfo(exe, args) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
            using (var p = Process.Start(psi)) { var o = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd(); p.WaitForExit(); return o; }
        }
    }
}
