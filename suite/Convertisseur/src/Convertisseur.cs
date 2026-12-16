// Convertisseur - audio, vidéo, images, PDF et documents Office, par lots, 100 % en local
// Développé by alex.b

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using AlexB;

[assembly: AssemblyTitle("Convertisseur")]
[assembly: AssemblyDescription("Convertisseur de fichiers audio, vidéo, images, PDF et Office")]
[assembly: AssemblyCompany("alex.b")]
[assembly: AssemblyProduct("Convertisseur")]
[assembly: AssemblyCopyright("by alex.b - 2026")]
[assembly: AssemblyVersion("1.1.1.0")]
[assembly: AssemblyFileVersion("1.1.1.0")]

namespace Convertisseur
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            AppInfo.Name = "Convertisseur"; AppInfo.Id = "Convertisseur"; AppInfo.Version = "1.1.1"; AppInfo.MachineWide = false;
            Engines.HookAssemblies();
            Boot.Run(() => new MainForm(args), false, null);
        }
    }

    class Job
    {
        public string Path; public Kind Kind; public ListViewItem Item;
    }

    // ===================================================================== Fenêtre principale
    class MainForm : CyberForm
    {
        const int MaxFiles = 5000;
        readonly List<Job> jobs = new List<Job>();
        readonly ListView list = new ListView();
        readonly ComboBox target = new ComboBox(), quality = new ComboBox();
        readonly Label compat = new Label(), outLabel = new Label(), drop = new Label();
        readonly RadioButton sameDir = new RadioButton(), otherDir = new RadioButton();
        readonly CheckBox merge = new CheckBox(), enhance = new CheckBox();
        readonly ComboBox enhanceMode = new ComboBox();
        readonly Label enhanceHint = new Label();
        readonly Chip addFiles = new Chip("+ Fichiers"), addDir = new Chip("+ Dossier"), remove = new Chip("Retirer"), clear = new Chip("Vider");
        readonly Chip pickDir = new Chip("Choisir…"), go = new Chip("CONVERTIR") { Primary = true }, cancel = new Chip("Annuler"), openOut = new Chip("Ouvrir le dossier");
        readonly NeonBar bar = new NeonBar();
        readonly LogBox log = new LogBox();
        Card opts;
        string chosenDir, lastOutput;
        CancellationTokenSource cts;
        bool running;

        public MainForm(string[] args) : base("CONVERTISSEUR", 980, 720)
        {
            Func<float, int> k = Theme.S;
            chosenDir = Prefs.Ini.Get("OutDir", "");
            if (chosenDir.Length > 0 && !Directory.Exists(chosenDir)) chosenDir = "";

            // ---- zone de dépôt + boutons d'ajout
            var top = new Card { Dock = DockStyle.Top, Height = k(74), Padding = new Padding(k(16), k(10), k(12), k(10)) };
            drop.Text = "Glisse tes fichiers ou dossiers ici\naudio · vidéo · images · PDF · Word · Excel · PowerPoint";
            drop.Font = new Font("Segoe UI Semibold", 10f); drop.AutoSize = false; drop.Dock = DockStyle.Fill; drop.TextAlign = ContentAlignment.MiddleLeft;
            var topBtns = new FlowLayoutPanel { Dock = DockStyle.Right, Width = k(380), FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Padding = new Padding(0, k(12), 0, 0) };
            topBtns.Controls.AddRange(new Control[] { addFiles, addDir, remove, clear });
            top.Controls.Add(drop); top.Controls.Add(topBtns);
            drop.BringToFront();

            // ---- file d'attente
            list.View = View.Details; list.FullRowSelect = true; list.HideSelection = false; list.BorderStyle = BorderStyle.None;
            list.Columns.Add("Fichier", k(380)); list.Columns.Add("Type", k(110)); list.Columns.Add("Taille", k(90)); list.Columns.Add("Statut", k(330));
            list.Dock = DockStyle.Fill;
            var listWrap = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, k(8), 0, k(8)) };
            listWrap.Controls.Add(list);

            // ---- options
            opts = new Card { Dock = DockStyle.Bottom, Height = k(96), Padding = new Padding(k(16), k(10), k(12), k(8)) };
            var l1 = new Label { Text = "Convertir en", AutoSize = true, Location = new Point(k(16), k(16)), Tag = "muted" };
            target.DropDownStyle = ComboBoxStyle.DropDownList; target.Location = new Point(k(110), k(12)); target.Width = k(300); target.FlatStyle = FlatStyle.Flat;
            compat.AutoSize = true; compat.Location = new Point(k(420), k(16)); compat.Tag = "muted";
            var l2 = new Label { Text = "Qualité", AutoSize = true, Location = new Point(k(640), k(16)), Tag = "muted" };
            quality.DropDownStyle = ComboBoxStyle.DropDownList; quality.Location = new Point(k(700), k(12)); quality.Width = k(220); quality.FlatStyle = FlatStyle.Flat;
            quality.Items.AddRange(new object[] { "Compacte (fichiers légers)", "Standard (recommandé)", "Haute (fichiers lourds)" });
            quality.SelectedIndex = Math.Max(0, Math.Min(2, Prefs.Ini.GetInt("Quality", 1)));

            var l3 = new Label { Text = "Enregistrer", AutoSize = true, Location = new Point(k(16), k(52)), Tag = "muted" };
            sameDir.Text = "à côté du fichier d'origine"; sameDir.AutoSize = false; sameDir.Size = new Size(k(200), k(24)); sameDir.Location = new Point(k(110), k(48));
            otherDir.Text = "dans :"; otherDir.AutoSize = false; otherDir.Size = new Size(k(72), k(24)); otherDir.Location = new Point(k(320), k(48));
            outLabel.AutoSize = false; outLabel.AutoEllipsis = true; outLabel.Location = new Point(k(400), k(52)); outLabel.Size = new Size(k(410), k(20)); outLabel.Tag = "accent";
            pickDir.Location = new Point(k(820), k(46));
            merge.Text = "Images vers PDF : regrouper toutes les images dans un seul PDF (une page par image)";
            merge.AutoSize = true; merge.Location = new Point(k(110), k(88)); merge.Visible = false;
            enhance.Text = "Améliorer la qualité des images par IA :"; enhance.AutoSize = true; enhance.Location = new Point(k(110), k(88)); enhance.Visible = false;
            enhance.Checked = Prefs.Ini.GetBool("Enhance", false);
            enhanceMode.DropDownStyle = ComboBoxStyle.DropDownList; enhanceMode.FlatStyle = FlatStyle.Flat; enhanceMode.Width = k(240);
            enhanceMode.Location = new Point(k(420), k(84)); enhanceMode.Visible = false;
            enhanceMode.Items.AddRange(new object[] { "Auto : 4K, sinon 1080p", "4K (3840 × 2160)", "Full HD 1080p (1920 × 1080)" });
            enhanceMode.SelectedIndex = Math.Max(0, Math.Min(2, Prefs.Ini.GetInt("EnhanceMode", 0)));
            enhanceHint.Text = "carte graphique · 5 à 60 s par photo"; enhanceHint.AutoSize = true; enhanceHint.Location = new Point(k(672), k(88)); enhanceHint.Tag = "muted"; enhanceHint.Visible = false;
            opts.Controls.AddRange(new Control[] { l1, target, compat, l2, quality, l3, sameDir, otherDir, outLabel, pickDir, merge, enhance, enhanceMode, enhanceHint });
            if (chosenDir.Length > 0 && Prefs.Ini.GetBool("UseOutDir", false)) otherDir.Checked = true; else sameDir.Checked = true;

            // ---- actions + progression
            var act = new Panel { Dock = DockStyle.Bottom, Height = k(48), Padding = new Padding(0, k(8), 0, k(4)) };
            go.Location = new Point(0, k(10)); go.Width = k(150);
            cancel.Location = new Point(k(160), k(10)); cancel.Enabled = false;
            openOut.Location = new Point(k(160) + cancel.Width + k(10), k(10)); openOut.Enabled = false;
            bar.Location = new Point(openOut.Right + k(16), k(20)); bar.Width = k(300); bar.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;
            act.Controls.AddRange(new Control[] { go, cancel, openOut, bar });
            act.Resize += (s, e) => bar.Width = Math.Max(k(60), act.ClientSize.Width - bar.Left - k(4));

            log.Dock = DockStyle.Bottom; log.Height = k(110);

            Body.Padding = new Padding(k(14), k(10), k(14), k(6));
            Body.Controls.Add(listWrap); Body.Controls.Add(top); Body.Controls.Add(opts); Body.Controls.Add(act); Body.Controls.Add(log);
            listWrap.BringToFront();

            // ---- glisser-déposer partout dans la fenêtre
            foreach (Control c in new Control[] { this, list, drop, top })
            {
                c.AllowDrop = true;
                c.DragEnter += (s, e) => e.Effect = !running && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
                c.DragDrop += (s, e) => { var paths = e.Data.GetData(DataFormats.FileDrop) as string[]; if (paths != null) AddPaths(paths); };
            }

            addFiles.Click += (s, e) => PickFiles();
            addDir.Click += (s, e) => PickFolder();
            remove.Click += (s, e) => RemoveSelected();
            clear.Click += (s, e) => { if (running) return; jobs.Clear(); list.Items.Clear(); RefreshTargets(); };
            list.KeyDown += (s, e) => { if (e.KeyCode == Keys.Delete) RemoveSelected(); };
            target.SelectedIndexChanged += (s, e) => RefreshCompat();
            quality.SelectedIndexChanged += (s, e) => { Prefs.Ini.Set("Quality", quality.SelectedIndex.ToString()); Prefs.Save(); };
            enhance.CheckedChanged += (s, e) => { Prefs.Ini.Set("Enhance", enhance.Checked); Prefs.Save(); RefreshCompat(); };
            enhanceMode.SelectedIndexChanged += (s, e) => { Prefs.Ini.Set("EnhanceMode", enhanceMode.SelectedIndex.ToString()); Prefs.Save(); };
            sameDir.CheckedChanged += (s, e) => RefreshOut();
            pickDir.Click += (s, e) => ChooseOut();
            go.Click += (s, e) => Start();
            cancel.Click += (s, e) => { if (cts != null) { cts.Cancel(); log.Line("Annulation demandée : arrêt après l'étape en cours…", "warn"); } };
            openOut.Click += (s, e) => OpenLast();
            FormClosing += (s, e) =>
            {
                if (running && !Ask(this, "Une conversion est en cours. L'arrêter et quitter ?")) { e.Cancel = true; return; }
                if (cts != null) cts.Cancel();
            };

            RefreshOut();
            RefreshTargets();
            log.Line("Prêt. Tout est converti sur ce PC : aucun fichier n'est envoyé sur Internet.", "muted");
            log.Line("Les fichiers d'origine ne sont jamais modifiés ni écrasés.", "muted");
            var miss = Engines.Missing();
            if (miss != null) log.Line("Moteurs manquants : " + miss + ". Réinstalle le Convertisseur (le Setup ou le dossier portable complet).", "bad", true);
            if (args != null && args.Length > 0) AddPaths(args);
        }

        // ---------------------------------------------------------------- file d'attente
        void PickFiles()
        {
            if (running) return;
            var exts = string.Join(";", Formats.Input.Keys.Select(x => "*." + x));
            using (var d = new OpenFileDialog { Multiselect = true, Title = "Fichiers à convertir", Filter = "Fichiers pris en charge|" + exts + "|Tous les fichiers|*.*" })
                if (d.ShowDialog(this) == DialogResult.OK) AddPaths(d.FileNames);
        }

        void PickFolder()
        {
            if (running) return;
            using (var d = new FolderBrowserDialog { Description = "Dossier à convertir (sous-dossiers compris)", ShowNewFolderButton = false })
                if (d.ShowDialog(this) == DialogResult.OK) AddPaths(new[] { d.SelectedPath });
        }

        // parcours manuel : un sous-dossier inaccessible ou un lien symbolique n'arrête pas l'ajout
        static IEnumerable<string> Walk(string root)
        {
            var stack = new Stack<string>(); stack.Push(root);
            while (stack.Count > 0)
            {
                var d = stack.Pop();
                string[] files = new string[0], dirs = new string[0];
                try { files = Directory.GetFiles(d); } catch { }
                try { dirs = Directory.GetDirectories(d); } catch { }
                foreach (var f in files) yield return f;
                foreach (var sub in dirs)
                {
                    try { if ((File.GetAttributes(sub) & FileAttributes.ReparsePoint) != 0) continue; } catch { continue; }
                    stack.Push(sub);
                }
            }
        }

        void AddPaths(IEnumerable<string> paths)
        {
            if (running) return;
            int added = 0, unknown = 0, dup = 0, empty = 0;
            var known = new HashSet<string>(jobs.Select(j => j.Path), StringComparer.OrdinalIgnoreCase);
            list.BeginUpdate();
            try
            {
                foreach (var p in paths)
                {
                    IEnumerable<string> files;
                    if (Directory.Exists(p)) files = Walk(p);
                    else if (File.Exists(p)) files = new[] { p };
                    else continue;
                    foreach (var f0 in files)
                    {
                        string f;
                        try { f = Path.GetFullPath(f0); } catch { continue; }
                        Kind kind;
                        if (!Formats.TryKind(f, out kind)) { unknown++; continue; }
                        if (Path.GetFileName(f).StartsWith("~$")) continue;              // fichier temporaire Office
                        if (!known.Add(f)) { dup++; continue; }
                        if (jobs.Count >= MaxFiles) { log.Line("Limite de " + MaxFiles + " fichiers atteinte : le reste n'est pas ajouté.", "warn"); goto done; }
                        long size = 0; try { size = new FileInfo(f).Length; } catch { }
                        bool cloud = Formats.IsCloudOnly(f);
                        if (size == 0) empty++;
                        var it = new ListViewItem(new[] { Path.GetFileName(f), Formats.KindName(kind) + " · " + Formats.Ext(f).ToUpperInvariant(), Fmt.Size(size),
                            size == 0 ? "Attention : fichier vide (0 octet)" : cloud ? "En attente (dans le cloud : sera téléchargé)" : "En attente" }) { ToolTipText = f };
                        if (size == 0) it.ForeColor = Theme.Current.Warn;
                        var job = new Job { Path = f, Kind = kind, Item = it };
                        it.Tag = job;
                        jobs.Add(job); list.Items.Add(it); added++;
                    }
                }
            }
            finally { list.EndUpdate(); }
            done:
            if (added > 0) log.Line(added + " fichier(s) ajouté(s).", "accent");
            if (unknown > 0) log.Line(unknown + " fichier(s) ignoré(s) : format non pris en charge.", "warn");
            if (dup > 0) log.Line(dup + " fichier(s) déjà dans la liste.", "muted");
            if (empty > 0) log.Line(empty + " fichier(s) vide(s) (0 octet) : abîmé(s) ou mal synchronisé(s), ils échoueront.", "warn");
            RefreshTargets();
        }

        void RemoveSelected()
        {
            if (running) return;
            foreach (ListViewItem it in list.SelectedItems.Cast<ListViewItem>().ToList()) { jobs.Remove((Job)it.Tag); list.Items.Remove(it); }
            RefreshTargets();
        }

        // ---------------------------------------------------------------- options
        void RefreshTargets()
        {
            var prev = target.SelectedItem as Target;
            var t = Formats.TargetsFor(jobs.Select(j => j.Kind));
            target.BeginUpdate(); target.Items.Clear(); target.Items.AddRange(t.ToArray()); target.EndUpdate();
            var keep = prev == null ? null : t.FirstOrDefault(x => x.Ext == prev.Ext);
            // sinon : le format qui concerne le plus de fichiers de la liste
            if (keep == null && t.Count > 0) keep = t.OrderByDescending(x => jobs.Count(j => Formats.CanConvert(j.Kind, x.Ext) && Formats.Ext(j.Path) != x.Ext)).First();
            if (keep != null) target.SelectedItem = keep;
            drop.Text = jobs.Count == 0 ? "Glisse tes fichiers ou dossiers ici\naudio · vidéo · images · PDF · Word · Excel · PowerPoint"
                                        : jobs.Count + " fichier(s) dans la liste\nglisse d'autres fichiers pour en ajouter";
            RefreshCompat();
        }

        void RefreshCompat()
        {
            var t = target.SelectedItem as Target;
            if (t == null) { compat.Text = jobs.Count == 0 ? "ajoute des fichiers" : ""; merge.Visible = enhance.Visible = enhanceMode.Visible = enhanceHint.Visible = false; opts.Height = Theme.S(96); go.Enabled = false; return; }
            enhance.Visible = enhanceMode.Visible = enhanceHint.Visible = Images.EnhanceTargets.Contains(t.Ext) && jobs.Any(j => j.Kind == Kind.Image);
            enhanceMode.Enabled = enhance.Checked && !running;
            bool enh = enhance.Visible && enhance.Checked;
            int ok = jobs.Count(j => Formats.CanConvert(j.Kind, t.Ext) && (Formats.Ext(j.Path) != t.Ext || (enh && j.Kind == Kind.Image)));
            compat.Text = ok + " / " + jobs.Count + " fichier(s) concerné(s)";
            compat.Tag = ok == jobs.Count ? "ok" : ok == 0 ? "bad" : "warn";
            compat.ForeColor = Theme.Current.ByName((string)compat.Tag);
            merge.Visible = t.Ext == "pdf" && jobs.Count(j => j.Kind == Kind.Image) >= 2;
            opts.Height = Theme.S(merge.Visible || enhance.Visible ? 124 : 96);
            go.Enabled = !running && ok > 0;
        }

        void RefreshOut()
        {
            outLabel.Text = chosenDir.Length > 0 ? chosenDir : "(aucun dossier choisi)";
            pickDir.Enabled = !running;
            if (otherDir.Checked && chosenDir.Length == 0) ChooseOut();
            Prefs.Ini.Set("UseOutDir", otherDir.Checked); Prefs.Save();
        }

        void ChooseOut()
        {
            using (var d = new FolderBrowserDialog { Description = "Dossier où enregistrer les fichiers convertis", ShowNewFolderButton = true })
            {
                if (chosenDir.Length > 0) d.SelectedPath = chosenDir;
                if (d.ShowDialog(this) == DialogResult.OK)
                {
                    chosenDir = d.SelectedPath; otherDir.Checked = true;
                    Prefs.Ini.Set("OutDir", chosenDir); Prefs.Save();
                }
                else if (chosenDir.Length == 0) sameDir.Checked = true;
            }
            outLabel.Text = chosenDir.Length > 0 ? chosenDir : "(aucun dossier choisi)";
        }

        void OpenLast()
        {
            try
            {
                if (lastOutput != null && File.Exists(lastOutput)) Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), "/select,\"" + lastOutput + "\"");
            }
            catch (Exception ex) { Warn(this, "Ouverture impossible : " + ex.Message); }
        }

        void SetRunning(bool r)
        {
            running = r;
            foreach (Control c in new Control[] { addFiles, addDir, remove, clear, target, quality, sameDir, otherDir, pickDir, merge, enhance, enhanceMode }) c.Enabled = !r;
            cancel.Enabled = r;
            go.Enabled = !r;
            if (!r) RefreshCompat();
        }

        void Status(Job j, string text, string color)
        {
            BeginInvoke(new Action(() =>
            {
                j.Item.SubItems[3].Text = text;
                j.Item.ForeColor = Theme.Current.ByName(color);
                j.Item.EnsureVisible();
            }));
        }

        // ---------------------------------------------------------------- conversion
        void Start()
        {
            var t = target.SelectedItem as Target;
            if (running || t == null || jobs.Count == 0) return;
            if (otherDir.Checked && (chosenDir.Length == 0 || !Directory.Exists(chosenDir))) { Warn(this, "Choisis d'abord le dossier de destination."); return; }
            var opt = new Options { Quality = quality.SelectedIndex, OutDir = otherDir.Checked ? chosenDir : null, MergeImagesToPdf = merge.Visible && merge.Checked,
                                   Enhance = enhance.Visible && enhance.Checked, EnhanceMode = enhanceMode.SelectedIndex };
            var batch = jobs.ToList();
            foreach (var j in batch) { j.Item.SubItems[3].Text = "En attente"; j.Item.ForeColor = Theme.Current.Text; }
            cts = new CancellationTokenSource();
            var tok = cts.Token;
            Proc.Token = () => tok;                                 // FFmpeg arrêté immédiatement sur « Annuler »
            SetRunning(true);
            bar.Value = 0;
            log.Line("── Conversion vers " + t.Ext.ToUpperInvariant() + " : " + batch.Count + " fichier(s)", "accent", true);
            // thread STA : obligatoire pour piloter Word / Excel / PowerPoint
            var th = new Thread(() => Worker(batch, t.Ext, opt, tok)) { IsBackground = true, Name = "conversion" };
            th.SetApartmentState(ApartmentState.STA);
            th.Start();
        }

        void Progress(double v) { try { BeginInvoke(new Action(() => bar.Value = v)); } catch { } }

        void Worker(List<Job> batch, string ext, Options opt, CancellationToken tok)
        {
            int ok = 0, ko = 0, skip = 0; var sw = Stopwatch.StartNew();
            using (var office = new Office())
            {
                try
                {
                    var todo = new List<Job>();
                    foreach (var j in batch)
                    {
                        if (!Formats.CanConvert(j.Kind, ext)) { Status(j, "Ignoré : " + Formats.KindName(j.Kind).ToLowerInvariant() + " → " + ext.ToUpperInvariant() + " impossible", "muted"); skip++; }
                        else if (Formats.Ext(j.Path) == ext && !(opt.Enhance && j.Kind == Kind.Image)) { Status(j, "Ignoré : déjà au format " + ext.ToUpperInvariant(), "muted"); skip++; }
                        else todo.Add(j);
                    }

                    // option : toutes les images dans un seul PDF
                    if (ext == "pdf" && opt.MergeImagesToPdf)
                    {
                        var imgs = todo.Where(j => j.Kind == Kind.Image).ToList();
                        if (imgs.Count >= 2)
                        {
                            todo.RemoveAll(j => j.Kind == Kind.Image);
                            var dir = opt.OutDir ?? Path.GetDirectoryName(imgs[0].Path);
                            var dst = Formats.FreeName(dir, "Images regroupées " + DateTime.Now.ToString("yyyy-MM-dd HH'h'mm"), "pdf");
                            foreach (var j in imgs) Status(j, "Regroupement en PDF…", "accent");
                            try
                            {
                                tok.ThrowIfCancellationRequested();
                                Images.MergeToPdf(imgs.Select(j => j.Path).ToList(), dst, opt.Quality);
                                foreach (var j in imgs) Status(j, "OK → " + Path.GetFileName(dst), "ok");
                                ok += imgs.Count; lastOutput = dst;
                                log.Line("✓ " + imgs.Count + " images → " + dst, "ok");
                            }
                            catch (OperationCanceledException) { throw; }
                            catch (Exception ex)
                            {
                                foreach (var j in imgs) Status(j, "Échec : " + Short(ex), "bad");
                                ko += imgs.Count; log.Line("✗ Regroupement PDF : " + Short(ex), "bad"); Log.Write("Regroupement PDF : " + ex);
                            }
                        }
                    }

                    for (int i = 0; i < todo.Count; i++)
                    {
                        tok.ThrowIfCancellationRequested();
                        var j = todo[i]; int idx = i;
                        Action<double> p = v => Progress((idx + Math.Max(0, Math.Min(1, v))) / todo.Count);
                        Status(j, "Conversion…", "accent");
                        try
                        {
                            var name = Path.GetFileName(j.Path);
                            var outs = ConvertOne(j, ext, opt, office, p, tok, msg => log.Line("  " + name + " : " + msg, "muted"));
                            lastOutput = outs.Last();
                            Status(j, "OK → " + (outs.Count == 1 ? Path.GetFileName(outs[0]) : outs.Count + " fichiers (" + Path.GetFileName(outs[0]) + "…)"), "ok");
                            log.Line("✓ " + Path.GetFileName(j.Path) + " → " + (outs.Count == 1 ? outs[0] : outs.Count + " pages dans " + Path.GetDirectoryName(outs[0])), "ok");
                            ok++;
                        }
                        catch (OperationCanceledException) { Status(j, "Annulé", "warn"); throw; }
                        catch (AlreadyLargeException ex) { Status(j, "Ignoré : " + ex.Message, "muted"); log.Line("· " + Path.GetFileName(j.Path) + " : " + ex.Message, "muted"); skip++; }
                        catch (Exception ex)
                        {
                            Status(j, "Échec : " + Short(ex), "bad");
                            log.Line("✗ " + Path.GetFileName(j.Path) + " : " + Short(ex), "bad");
                            Log.Write("Échec " + j.Path + " -> " + ext + " : " + ex);
                            ko++;
                        }
                        p(1);
                    }
                }
                catch (OperationCanceledException) { log.Line("Conversion annulée.", "warn", true); }
                catch (Exception ex) { log.Line("Erreur inattendue : " + ex.Message, "bad", true); Log.Write("Worker : " + ex); }
            }
            var summary = ok + " réussi(s), " + ko + " échec(s), " + skip + " ignoré(s) — " + sw.Elapsed.ToString(@"m\:ss");
            Log.Write("Lot " + ext + " : " + summary);
            try
            {
                BeginInvoke(new Action(() =>
                {
                    Proc.Token = null;
                    SetRunning(false);
                    openOut.Enabled = lastOutput != null;
                    bar.Value = ko == 0 && ok > 0 ? 1 : bar.Value;
                    log.Line("── Terminé : " + summary, ko == 0 ? "ok" : "warn", true);
                }));
            }
            catch { }
        }

        static List<string> ConvertOne(Job j, string ext, Options opt, Office office, Action<double> p, CancellationToken tok, Action<string> note)
        {
            var dir = opt.OutDir ?? Path.GetDirectoryName(j.Path);
            var baseName = Path.GetFileNameWithoutExtension(j.Path);
            if (j.Kind == Kind.Image && opt.Enhance && Images.EnhanceTargets.Contains(ext))
                return new List<string> { Images.Enhance(j.Path, dir, baseName, ext, opt.Quality, opt.EnhanceMode, p, note) };
            if (j.Kind == Kind.Pdf && (ext == "png" || ext == "jpg"))
                return PdfRender.Convert(j.Path, dir, baseName, ext, opt.Quality, p, tok);
            var dst = Formats.FreeName(dir, baseName, ext);
            switch (j.Kind)
            {
                case Kind.Audio:
                case Kind.Video:
                    Media.Convert(j.Path, dst, ext, opt.Quality, p); break;
                case Kind.Image:
                    Images.Convert(j.Path, dst, ext, opt.Quality); break;
                default:
                    office.Convert(j.Kind, j.Path, dst, ext); break;
            }
            if (!File.Exists(dst)) throw new InvalidOperationException("aucun fichier produit");
            return new List<string> { dst };
        }

        static string Short(Exception ex)
        {
            var m = (ex.InnerException != null && ex is TargetInvocationException ? ex.InnerException : ex).Message.Replace("\r", " ").Replace("\n", " ");
            return m.Length > 160 ? m.Substring(0, 160) + "…" : m;
        }
    }
}
