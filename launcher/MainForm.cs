using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace SHDVRInstaller
{
    sealed class MainForm : Form
    {
        readonly Settings settings;
        GamePaths paths;

        readonly PakComponent llod = new PakComponent("Last Light of Dawn", "Part 1 and Part 2, plus any optional files",
            p => p.Llod, new Regex("."), p => new LlodOverlay(p));
        readonly PakComponent textures = new PakComponent("Enhanced 4k Texture Pack", "one or more texture pack files",
            p => p.Mods, new Regex(@"^99\d-VRTexture", RegexOptions.IgnoreCase));

        // Descriptions shown when the pointer is on a toggle's name (not on its box).
        const string LlodTip = "HARDCORE. GRIMDARK. NO MERCY. FOR THE LION ! ....... IN THE DARKNESS OF SPACE, NO ONE CAN HEAR YOU ...\n\n" +
            "Last Light of Dawn is a hardcore overhaul mod for Space Hulk: Deathwing Enhanced Edition, containing thousands of fixes, " +
            "gameplay changes, tweaks, and other enhancements.";
        const string TexturesTip = "Switches every installed texture pack on or off. Choose packs switches them one at a time.";
        const string HapticsTip = "Enable enhanced haptic responses on supported hardware. Requires BHaptics Player for BHaptics support.";
        const string VramTip = "How much of your graphics card's memory the textures may use: pick your card's size. " +
            "Written to the VR profile's user_script.txt and used from the next game start.\n\n" +
            "32 GB: every texture fully loaded at full resolution (8 GB texture pool).\n" +
            "24 GB: a 6 GB pool; distant and unseen textures lose detail first.\n" +
            "16 GB: a 3 GB pool, and every texture one step down (4K shows as 2K).\n" +
            "8 GB: as 16 GB in a 1.5 GB pool; distant and unseen textures drop further.";
        const string UpscalerTip = "What anti-aliases and upscales the game in place of its own TAA.\n\n" +
            "Off: the game's own TAA.\n" +
            "DLSS: NVIDIA DLSS, for NVIDIA RTX graphics cards.\n" +
            "FSR: AMD FidelityFX Super Resolution, for other graphics cards (FSR 4 on the AMD cards that have it). " +
            "Downloaded the first time you pick it.\n\n" +
            "The quality next to it is the render scale (r.ScreenPercentage, per eye in VR); at 100% the game renders at full " +
            "resolution and the upscaler only anti-aliases (DLAA / Native AA). Changes take effect the next time the game starts.";

        /// <summary>The order of the options under Space Hulk Deathwing VR, by their names.</summary>
        static readonly string[] VrOptionOrder = { "Play style", "Upscaler", "Active Reload", "Hide Hood", "Tourist Mode", SkipIntro.Title, "Project Grim Dark" };

        readonly ThemedTip tip = new ThemedTip();
        TableLayoutPanel root;
        Banner banner;
        Expander logToggle, gameToggle;
        ThemedCheckBox[] pakChecks, scriptChecks;
        Label[] pakNotes, scriptNotes;
        TextBox gameBox, logBox;
        Card gameCard, vrCard;
        bool autoExpanding;  // the VR card opening for an update: not remembered as the player's choice
        string expandedFor;  // the update it last opened for
        TableLayoutPanel gameLine;
        Label gamePath;
        LinkLabel gameChange;
        Label gameStatus, vrStatus, upscaleNote, llodStatus, texStatus, hapticsStatus, noticeText;
        TableLayoutPanel texRow;
        ThemedButton browse, vrInstall, vrUpdate, llodInstall, llodUpdate, texInstall, texUpdate, hapticsInstall, hapticsUpdate, launch, launchFlat, noticeButton;
        TableLayoutPanel launchRow; // LAUNCH IN VR, and LAUNCH FLATSCREEN beside it once the VR release supports it
        ThemedCheckBox llodCheck, texCheck, hapticsCheck, skipCheck;
        Label skipNote;
        // Upscaler: Off / DLSS / FSR (UpscalerMode order), and the render scale next to it.
        ThemedDropDown upscalerPick, upscaleLevel, vramLevel;
        ThemedDropDown[] scriptPicks;
        // Active Reload's Visual Guide: None / Default / Custom (a colour swatch and an opacity slider, shown for Custom).
        ThemedDropDown guidePick;
        ColorSwatch guideSwatch;
        ThemedSlider guideSlider;
        Label guideName, guideValue;
        VisualGuide visualGuide = new VisualGuide();
        Label vramNote;
        PopupButton texPacks;
        CheckTree texTree;
        Panel notice;
        ThemedProgress bar;
        readonly Timer progressTimer = new Timer { Interval = 100 };

        bool busy, suppressToggle;
        double progress;
        string gpu; // NVIDIA RTX adapter name; "" = none found; null = not known (yet)

        // What the update check found (null until it has run, or when that source could not be reached).
        Updates.LauncherRelease launcherUpdate;
        VrMod.Release vrLatest;
        VrMod.Asset dlssLatest, fsrLatest, hapticsLatest;
        string llodLatest;
        List<Updates.NexusFile> texNexus;

        public MainForm()
        {
            Updates.CleanUp();
            settings = new Settings(GamePaths.ForUser("").Data);
            try { settings.Load(); } catch { }
            paths = GamePaths.ForUser(settings.GamePath);
            BuildUi();
            try { TextureBudget.Upgrade(paths, Log); } catch (Exception ex) { Log("Video memory: " + ex.Message); }
            // A flatscreen game that ended without its watcher (the PC was shut down) left the VR-only paks renamed.
            if (paths.GameValid) try { FlatMode.Leave(paths, Log); } catch (Exception ex) { Log("Flatscreen: " + ex.Message); }
            progressTimer.Tick += (s, e) => bar.Value = progress;
            progressTimer.Start();
            RefreshStatus();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Native.DarkTitleBar(Handle);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            var area = Screen.FromControl(this).WorkingArea;
            if (Height > area.Height) { Height = area.Height; Top = area.Top; }
            AlignPickers();
            BeginInvoke(new Action(FitTexStatus)); // once laid out at the screen's scale
            FitHeight();
            Task.Run(() =>
            {
                string name = Dlss.NvidiaRtx();
                try { BeginInvoke(new Action(() => { gpu = name; RefreshStatus(); })); } catch (InvalidOperationException) { }
            });
            CheckForUpdates();
        }

        /// <summary>Asks GitHub (launcher, VR mod, DLSS, FSR) and Nexus (Last Light of Dawn) what is current; nothing is installed.</summary>
        void CheckForUpdates()
        {
            Log("Launcher " + Updates.Own.ToString(2) + ". Checking for updates ...");
            Task.Run(() =>
            {
                Updates.LauncherRelease launcher = null;
                VrMod.Release vr = null;
                VrMod.Asset dlss = null, fsr = null, haptics = null;
                string llodVersion = null;
                List<Updates.NexusFile> texFiles = null;
                var failed = new List<string>();
                try { launcher = Updates.GetLauncher(Config.GitHubRepo); } catch (Exception ex) { failed.Add("launcher (" + ex.Message + ")"); }
                try { vr = VrMod.GetLatest(Config.GitHubRepo); dlss = Dlss.GetPackage(Config.GitHubRepo); } catch (Exception ex) { failed.Add("VR mod (" + ex.Message + ")"); }
                try { fsr = Fsr.GetPackage(Config.GitHubRepo); } catch (Exception ex) { failed.Add("FSR (" + ex.Message + ")"); }
                try { haptics = Haptics.GetPackage(Config.GitHubRepo); } catch (Exception ex) { failed.Add(Haptics.Title + " (" + ex.Message + ")"); }
                try { llodVersion = Updates.NexusVersion(Config.LlodModId); } catch (Exception ex) { failed.Add("Last Light of Dawn (" + ex.Message + ")"); }
                try { texFiles = Updates.NexusFiles(Config.TexturesModId); } catch (Exception ex) { failed.Add(textures.Name + " (" + ex.Message + ")"); }
                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        vrLatest = vr;
                        dlssLatest = dlss;
                        fsrLatest = fsr;
                        hapticsLatest = haptics;
                        llodLatest = llodVersion;
                        texNexus = texFiles;
                        foreach (var f in failed) Log("Could not check " + f + ".");
                        if (launcher != null && launcher.Version > Updates.Own)
                        {
                            launcherUpdate = launcher;
                            noticeText.Text = "Launcher " + launcher.Version.ToString(2) + " is available (this is " + Updates.Own.ToString(2) + ").";
                            notice.Visible = true;
                            FitHeight();
                        }
                        Log("Latest: launcher " + (launcher?.Version.ToString(2) ?? "?") + ", VR mod " + (vr?.Tag ?? "?") +
                            ", DLSS " + (dlss?.Name ?? "?") + ", FSR " + (fsr?.Name ?? "?") + ", haptics " + (haptics != null ? Haptics.Version(haptics.Name) : "?") +
                            ", Last Light of Dawn " + (llodVersion ?? "?") +
                            ", texture pack files " + (texFiles != null ? texFiles.Count(f => f.Category == "MAIN").ToString() : "?") + ".");
                        RefreshStatus();
                    }));
                }
                catch (InvalidOperationException) { }
            });
        }

        // ---------------------------------------------------------------- layout

        void BuildUi()
        {
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Segoe UI", 9.5f);
            BackColor = Palette.Back;
            ForeColor = Palette.Bone;
            Text = "Space Hulk: Deathwing VR";
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(820, 942);
            MinimumSize = new Size(720, 360);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            banner = new Banner { Subtitle = "VR launcher   ·   UEVR profile   ·   Last Light of Dawn   ·   Enhanced 4k Texture Pack" };

            // Launcher update notice, shown under the banner when the "Launcher" release is newer than this exe.
            notice = new Panel { Dock = DockStyle.Top, Height = 46, BackColor = Palette.GreenDeep, Padding = new Padding(16, 7, 16, 7), Visible = false };
            var nt = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Margin = new Padding(0) };
            nt.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            nt.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            noticeText = new Label { AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = Palette.GoldBright };
            noticeButton = Btn("Update launcher");
            noticeButton.Click += (s, e) => SelfUpdate();
            nt.Controls.Add(noticeText, 0, 0);
            nt.Controls.Add(noticeButton, 1, 0);
            notice.Controls.Add(nt);
            root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(14, 12, 14, 12), BackColor = Palette.Back };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

            // Game folder: a full card only while the folder is not valid (first run, moved game); otherwise one line at the bottom.
            gameCard = new Card("Game folder") { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
            var gt = Grid(2);
            gt.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            gt.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            gameBox = new TextBox { BorderStyle = BorderStyle.None, ForeColor = Palette.Bone, Text = settings.GamePath };
            var gameWell = new Well(gameBox, new Padding(8, 6, 8, 5)) { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill, Margin = new Padding(0, 2, 0, 2) };
            browse = Btn("Browse...");
            browse.Click += (s, e) => Browse();
            gameStatus = new Label { AutoSize = true, Margin = new Padding(0, 6, 0, 0) };
            gt.Controls.Add(gameWell, 0, 0);
            gt.Controls.Add(browse, 1, 0);
            gt.Controls.Add(gameStatus, 0, 1);
            gt.SetColumnSpan(gameStatus, 2);
            gameCard.Controls.Add(gt);
            gameBox.TextChanged += (s, e) =>
            {
                paths = GamePaths.ForUser(gameBox.Text);
                settings.GamePath = paths.Game;
                try { settings.Save(); } catch { }
                RefreshStatus();
            };

            // Space Hulk Deathwing VR (+ DLSS / FSR)
            vrCard = new Card("Space Hulk Deathwing VR") { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
            var vt = RowGrid();
            vrStatus = StatusLabel();
            vrInstall = Btn("Install");
            vrUpdate = Btn("Update");
            vrInstall.Click += (s, e) => VrInstall(false);
            vrUpdate.Click += (s, e) => VrInstall(true);
            // Upscaler: a picker like Play style's (Off / DLSS / FSR), then the render scale and a note.
            upscalerPick = new ThemedDropDown
            {
                Items = new[] { UpscalerMode.Off, UpscalerMode.Dlss, UpscalerMode.Fsr }.Select(Dlss.Name).ToArray(),
                AutoSize = true, MinimumSize = new Size(100, 30), Anchor = AnchorStyles.Left, Margin = new Padding(0, 2, 8, 2),
            };
            upscalerPick.Picked += UpscalerPicked;
            upscaleLevel = new ThemedDropDown
            {
                Items = LevelItems(UpscalerMode.Dlss),
                AutoSize = true, MinimumSize = new Size(190, 30), Anchor = AnchorStyles.Left, Margin = new Padding(0, 2, 12, 2),
            };
            upscaleLevel.Picked += LevelPicked;
            upscaleNote = new Label { AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = Palette.BoneDim, Margin = new Padding(4, 0, 0, 0) };
            var upscalerName = new Label { Text = "Upscaler", AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = Palette.Bone, Margin = new Padding(22, 0, 14, 0) };
            tip.SetToolTip(upscalerName, UpscalerTip);
            var upscalerRow = OptionRow(upscalerName, upscalerPick, upscaleLevel, upscaleNote);
            vt.Controls.Add(vrStatus, 0, 0);
            vt.SetColumnSpan(vrStatus, 2);
            vt.Controls.Add(vrInstall, 2, 0);
            vt.Controls.Add(vrUpdate, 3, 0);
            // The option rows are built first, then placed in VrOptionOrder.
            var optionRows = new List<KeyValuePair<string, Control>> { new KeyValuePair<string, Control>("Upscaler", upscalerRow) };
            // Game toggles that are paks (Tourist Mode, Hide Hood from the release; Project Grim Dark from Nexus), each switched on or off by renaming.
            pakChecks = new ThemedCheckBox[PakToggle.Shown.Length];
            pakNotes = new Label[PakToggle.Shown.Length];
            for (int i = 0; i < PakToggle.Shown.Length; i++)
            {
                var t = PakToggle.Shown[i];
                var box = pakChecks[i] = new ThemedCheckBox();
                box.CheckedChanged += (s, e) => PakToggled(t, box);
                pakNotes[i] = Note();
                optionRows.Add(new KeyValuePair<string, Control>(t.Title, OptionRow(Toggle(box, t.Title, t.Description, t.Url), pakNotes[i])));
            }
            // Game toggles that are release scripts (Active Reload = ZZ_Reload.lua), each switched on or off by renaming.
            scriptChecks = new ThemedCheckBox[ScriptToggle.All.Length];
            scriptPicks = new ThemedDropDown[ScriptToggle.All.Length];
            scriptNotes = new Label[ScriptToggle.All.Length];
            for (int i = 0; i < ScriptToggle.All.Length; i++)
            {
                var t = ScriptToggle.All[i];
                scriptNotes[i] = Note();
                FlowLayoutPanel row;
                if (t.Choices != null)
                {
                    // A picker (Play style): the first choice runs the script, the second switches it off.
                    var pick = scriptPicks[i] = new ThemedDropDown
                    {
                        Items = t.Choices, AutoSize = true, MinimumSize = new Size(190, 30), Anchor = AnchorStyles.Left, Margin = new Padding(0, 2, 12, 2),
                    };
                    pick.Picked += index => ScriptPicked(t, index);
                    var name = new Label { Text = t.Title, AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = Palette.Bone, Margin = new Padding(22, 0, 14, 0) };
                    if (!string.IsNullOrEmpty(t.Description)) tip.SetToolTip(name, t.Description);
                    row = OptionRow(name, pick, scriptNotes[i]);
                }
                else
                {
                    var box = scriptChecks[i] = new ThemedCheckBox();
                    box.CheckedChanged += (s, e) => ScriptToggled(t, box);
                    row = OptionRow(Toggle(box, t.Title, t.Description), scriptNotes[i]);
                    // Active Reload's row (2026-10-29: "[ ./ ] Active Reload   Visual Guide [ dropdown box entry here ]"): no hover text yet.
                    if (t.Title == "Active Reload") row.Controls.AddRange(GuideControls());
                }
                optionRows.Add(new KeyValuePair<string, Control>(t.Title, row));
            }
            // Skip Startup Videos: the game's logo movie renamed (vanilla and Last Light of Dawn alike).
            skipCheck = new ThemedCheckBox();
            skipCheck.CheckedChanged += (s, e) => SkipIntroToggled();
            skipNote = Note();
            optionRows.Add(new KeyValuePair<string, Control>(SkipIntro.Title, OptionRow(Toggle(skipCheck, SkipIntro.Title, null), skipNote)));
            int vrRow = 1;
            foreach (var kv in optionRows.OrderBy(kv => Array.IndexOf(VrOptionOrder, kv.Key) is int k && k >= 0 ? k : VrOptionOrder.Length)) // stable: unlisted rows follow
            {
                vt.Controls.Add(kv.Value, 0, vrRow);
                vt.SetColumnSpan(kv.Value, 4);
                vrRow++;
            }
            var vrLink = AddLink(vt, vrRow, "github.com/" + Config.GitHubRepo + "/releases", "https://github.com/" + Config.GitHubRepo + "/releases");
            vrCard.Controls.Add(vt);
            vrCard.Details.AddRange(new Control[] { vrStatus, vrInstall, vrUpdate, vrLink });

            // Last Light of Dawn
            var llodCard = new Card("Last Light of Dawn - In the Heart of Shadow") { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
            var lt = RowGrid();
            llodCheck = new ThemedCheckBox();
            llodCheck.CheckedChanged += (s, e) => LlodToggled();
            llodStatus = StatusLabel();
            llodInstall = Btn("Install");
            llodUpdate = Btn("Update");
            llodInstall.Click += (s, e) => NexusInstall(llod, Config.LlodNexusUrl, false);
            llodUpdate.Click += (s, e) => NexusInstall(llod, Config.LlodNexusUrl, true);
            lt.Controls.Add(Toggle(llodCheck, "Enabled", LlodTip), 0, 0);
            lt.Controls.Add(llodStatus, 1, 0);
            lt.Controls.Add(llodInstall, 2, 0);
            lt.Controls.Add(llodUpdate, 3, 0);
            var llodLink = AddLink(lt, 1, "Nexus Mods page", Config.LlodNexusUrl);
            llodCard.Controls.Add(lt);
            llodCard.Details.AddRange(new Control[] { llodStatus, llodInstall, llodUpdate, llodLink });

            // Enhanced 4k Texture Pack: one row like the others; the per-pack checkboxes open from "Choose packs".
            var texCard = new Card(textures.Name) { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
            var tt = texRow = RowGrid();
            texCheck = new ThemedCheckBox();
            texCheck.CheckedChanged += (s, e) => TexturesToggled();
            // The status takes the room Choose packs leaves and ends in "..." past it (FitTexStatus), never pushing it out.
            texStatus = new LineLabel { Anchor = AnchorStyles.Left, ForeColor = Palette.Bone, Margin = new Padding(0, 0, 4, 0) };
            texStatus.TextChanged += (s, e) => FitTexStatus();
            texTree = new CheckTree { CheckBoxes = true, HideSelection = true, ShowNodeToolTips = true, ShowLines = false, ShowRootLines = false };
            texTree.BeforeCheck += (s, e) => { if (!suppressToggle && (busy || !paths.GameValid)) e.Cancel = true; };
            texTree.AfterCheck += TextureChecked;
            texPacks = new PopupButton(new Well(texTree, new Padding(6, 6, 2, 6))) { Text = "Choose packs", AutoSize = true, MinimumSize = new Size(0, 30), Anchor = AnchorStyles.Left, Margin = new Padding(0) };
            var texMiddle = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Anchor = AnchorStyles.Left, Margin = new Padding(0) };
            texMiddle.Controls.AddRange(new Control[] { texStatus, texPacks });
            tt.SizeChanged += (s, e) => FitTexStatus();
            texInstall = Btn("Install");
            texUpdate = Btn("Update");
            texInstall.Click += (s, e) => NexusInstall(textures, Config.TexturesNexusUrl, false);
            texUpdate.Click += (s, e) => NexusInstall(textures, Config.TexturesNexusUrl, true);
            tt.Controls.Add(Toggle(texCheck, "Enabled", TexturesTip), 0, 0);
            tt.Controls.Add(texMiddle, 1, 0);
            tt.Controls.Add(texInstall, 2, 0);
            tt.Controls.Add(texUpdate, 3, 0);
            // Video memory: the texture streaming budget presets (TextureBudget) in user_script.txt.
            vramLevel = new ThemedDropDown
            {
                Items = TextureBudget.Presets.Select(x => x.Label).ToArray(),
                AutoSize = true, MinimumSize = new Size(190, 30), Anchor = AnchorStyles.Left, Margin = new Padding(0, 2, 12, 2),
            };
            vramLevel.Picked += VramPicked;
            vramNote = Note();
            var vramName = new Label { Text = "Video memory", AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = Palette.Bone, Margin = new Padding(22, 0, 14, 0) };
            tip.SetToolTip(vramName, VramTip);
            var vramRow = OptionRow(vramName, vramLevel, vramNote);
            tt.Controls.Add(vramRow, 0, 1);
            tt.SetColumnSpan(vramRow, 4);
            var texLink = AddLink(tt, 2, "Nexus Mods page", Config.TexturesNexusUrl);
            texCard.Controls.Add(tt);
            texCard.Details.AddRange(new Control[] { texStatus, texInstall, texUpdate, vramRow, texLink });

            // BHaptics and ProTube Support: the "haptics" release's package in the UEVR profile's scripts folder.
            var hapticsCard = new Card(Haptics.Title) { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
            var ht = RowGrid();
            hapticsCheck = new ThemedCheckBox();
            hapticsCheck.CheckedChanged += (s, e) => HapticsToggled();
            hapticsStatus = StatusLabel();
            hapticsInstall = Btn("Install");
            hapticsUpdate = Btn("Update");
            hapticsInstall.Click += (s, e) => HapticsInstall(false);
            hapticsUpdate.Click += (s, e) => HapticsInstall(true);
            ht.Controls.Add(Toggle(hapticsCheck, "Enabled", HapticsTip), 0, 0);
            ht.Controls.Add(hapticsStatus, 1, 0);
            ht.Controls.Add(hapticsInstall, 2, 0);
            ht.Controls.Add(hapticsUpdate, 3, 0);
            var hapticsLink = AddLink(ht, 1, "bHaptics vest + sleeves   ·   ProTube gunstock",
                "https://github.com/" + Config.GitHubRepo + "/releases/tag/" + Haptics.ReleaseTag);
            hapticsCard.Controls.Add(ht);
            hapticsCard.Details.AddRange(new Control[] { hapticsStatus, hapticsInstall, hapticsUpdate, hapticsLink });

            // Collapsible cards (title, rule and toggles stay); which ones are collapsed is remembered.
            foreach (var (card, key) in new[] { (vrCard, "vr"), (llodCard, "llod"), (texCard, "textures"), (hapticsCard, "haptics") })
            {
                card.Collapsible = true;
                card.Collapsed = settings.CollapsedCards.Contains(key);
                card.CollapsedChanged += () =>
                {
                    if (autoExpanding) { FitHeight(); return; }
                    if (card.Collapsed) settings.CollapsedCards.Add(key); else settings.CollapsedCards.Remove(key);
                    try { settings.Save(); } catch { }
                    FitHeight();
                };
            }

            // Log and game folder: collapsed under their expanders; LAUNCH is the last thing in the window.
            launch = new ThemedButton
            {
                Text = "LAUNCH IN VR", Primary = true, Dock = DockStyle.Fill, Height = 56,
                Margin = new Padding(0, 2, 0, 0), Font = Fonts.Heading(13f),
            };
            launch.Click += (s, e) => Launch();
            launchFlat = new ThemedButton
            {
                Text = "LAUNCH FLATSCREEN", Dock = DockStyle.Fill, Height = 56,
                Margin = new Padding(10, 2, 0, 0), Font = Fonts.Heading(13f), Visible = false,
            };
            launchFlat.Click += (s, e) => LaunchFlat();
            launchRow = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2, Margin = new Padding(0) };
            launchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            launchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 0));
            launchRow.Controls.Add(launch, 0, 0);
            launchRow.Controls.Add(launchFlat, 1, 0);
            bar = new ThemedProgress { Dock = DockStyle.Fill, Height = 8, Margin = new Padding(0, 0, 0, 10) };
            logBox = new TextBox
            {
                Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.None,
                ForeColor = Palette.BoneDim, Font = new Font("Consolas", 8.5f),
            };
            Native.DarkControl(logBox);
            var logWell = new Well(logBox, new Padding(8, 6, 2, 6)) { Dock = DockStyle.Fill, Height = 180, MinimumSize = new Size(0, 180), Margin = new Padding(0, 0, 0, 10), Visible = false };
            var filler = new Panel { Dock = DockStyle.Fill, Height = 0, Margin = new Padding(0) };

            logToggle = new Expander("Log") { AutoSize = true, Margin = new Padding(0, 0, 22, 0) };
            gameToggle = new Expander("Game folder") { AutoSize = true, Margin = new Padding(0) };
            var guideLink = new LinkLabel
            {
                Text = "Controls guide", AutoSize = true, Margin = new Padding(0, 2, 22, 0), LinkBehavior = LinkBehavior.HoverUnderline,
                LinkColor = Palette.Gold, ActiveLinkColor = Palette.GoldBright, VisitedLinkColor = Palette.Gold,
            };
            guideLink.LinkClicked += (s, e) => ShowGuide();
            var footer = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = new Padding(0, 0, 0, 8) };
            footer.Controls.AddRange(new Control[] { guideLink, logToggle, gameToggle });

            gameLine = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 3, Margin = new Padding(0, 0, 0, 10), Visible = false };
            gameLine.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            gameLine.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            gameLine.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var gameCaption = new Label { Text = "Game folder:", AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = Palette.Muted, Margin = new Padding(0, 0, 6, 0) };
            gamePath = new Label { AutoSize = false, AutoEllipsis = true, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Palette.BoneDim, Margin = new Padding(0) };
            gameChange = new LinkLabel
            {
                Text = "Change", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(10, 0, 0, 0), LinkBehavior = LinkBehavior.HoverUnderline,
                LinkColor = Palette.Gold, ActiveLinkColor = Palette.GoldBright, VisitedLinkColor = Palette.Gold, DisabledLinkColor = Palette.Muted,
            };
            gameChange.LinkClicked += (s, e) => Browse();
            gameLine.Controls.Add(gameCaption, 0, 0);
            gameLine.Controls.Add(gamePath, 1, 0);
            gameLine.Controls.Add(gameChange, 2, 0);

            // The free space goes to the filler, or to the log while it is open, so LAUNCH stays at the bottom.
            var rows = new Control[] { gameCard, vrCard, llodCard, texCard, hapticsCard, filler, footer, logWell, gameLine, bar, launchRow };
            int fillerRow = Array.IndexOf(rows, filler), logRow = Array.IndexOf(rows, logWell);
            foreach (Control c in rows)
            {
                root.RowStyles.Add(c == filler ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));
                root.Controls.Add(c);
            }
            logToggle.Content.Add(logWell);
            gameToggle.Content.Add(gameLine);
            logToggle.ExpandedChanged += () =>
            {
                root.RowStyles[fillerRow] = logToggle.Expanded ? new RowStyle(SizeType.AutoSize) : new RowStyle(SizeType.Percent, 100);
                root.RowStyles[logRow] = logToggle.Expanded ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize);
                FitHeight();
                if (logToggle.Expanded) { logBox.SelectionStart = logBox.TextLength; logBox.ScrollToCaret(); }
            };
            gameToggle.ExpandedChanged += FitHeight;

            Controls.Add(root);
            Controls.Add(notice);
            Controls.Add(banner); // docked first (last added): banner, then the notice, then the fill area
            ActiveControl = launch;
            ResumeLayout(false);
            PerformLayout();
        }

        static TableLayoutPanel Grid(int columns) => new TableLayoutPanel
        {
            Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = columns, Margin = new Padding(0),
        };

        /// <summary>The shared row layout: [toggle] [status, fills] [Install] [Update], so the buttons line up across cards.</summary>
        static TableLayoutPanel RowGrid()
        {
            var t = Grid(4);
            t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            return t;
        }

        static ThemedButton Btn(string text) => new ThemedButton
        {
            Text = text, AutoSize = true, MinimumSize = new Size(104, 32), Margin = new Padding(8, 0, 0, 0),
        };

        static Label StatusLabel() => new Label { AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = Palette.Bone, Margin = new Padding(0) };

        static Label Note() => new Label { AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = Palette.BoneDim, Margin = new Padding(4, 0, 0, 0) };

        /// <summary>
        /// A checkbox with its name as a separate label: the pointer on the name shows the description, on the box it shows none.
        /// Clicking the name toggles the box, as clicking the box does; with a url it opens that page instead (installed or not).
        /// </summary>
        Control Toggle(ThemedCheckBox box, string name, string description, string url = null)
        {
            box.Text = "";
            box.AutoSize = true;
            box.Anchor = AnchorStyles.Left;
            box.Margin = new Padding(0, 0, 6, 0);
            var label = new Label { Text = name, AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = Palette.Bone, Margin = new Padding(0, 0, 14, 0), Cursor = Cursors.Hand };
            if (url != null) label.Click += (s, e) => OpenUrl(url);
            else label.Click += (s, e) => { if (box.Enabled) box.Checked = !box.Checked; };
            box.EnabledChanged += (s, e) => label.ForeColor = box.Enabled ? Palette.Bone : Palette.Muted;
            if (!string.IsNullOrEmpty(description)) tip.SetToolTip(label, description);
            var row = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Anchor = AnchorStyles.Left, Margin = new Padding(0) };
            row.Controls.AddRange(new Control[] { box, label });
            return row;
        }

        /// <summary>The Visual Guide's controls, for the Active Reload row: its name, the mode picker, and for Custom the
        /// colour (the Windows colour picker) and the opacity.</summary>
        Control[] GuideControls()
        {
            guideName = new Label { Text = VisualGuide.Title, AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = Palette.Bone, Margin = new Padding(22, 0, 14, 0) };
            guidePick = new ThemedDropDown
            {
                Items = VisualGuide.Modes, AutoSize = true, MinimumSize = new Size(190, 30), Anchor = AnchorStyles.Left, Margin = new Padding(0, 2, 12, 2),
            };
            guidePick.Picked += index => { visualGuide.Mode = index; GuideChanged(); };
            guideSwatch = new ColorSwatch { AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 2, 8, 2), Visible = false };
            guideSwatch.Click += (s, e) => GuideColor();
            guideSlider = new ThemedSlider { Anchor = AnchorStyles.Left, Margin = new Padding(0, 2, 4, 2), Visible = false };
            guideSlider.Size = guideSlider.GetPreferredSize(Size.Empty);
            guideSlider.ValueChanged += () => guideValue.Text = guideSlider.Value + "%";
            guideSlider.Committed += () => { visualGuide.Strength = guideSlider.Value; GuideChanged(); };
            guideValue = new Label { AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = Palette.BoneDim, Margin = new Padding(0, 0, 4, 0), Visible = false };
            return new Control[] { guideName, guidePick, guideSwatch, guideSlider, guideValue };
        }

        void GuideColor()
        {
            using (var dlg = new ColorDialog { FullOpen = true, AnyColor = true, Color = Color.FromArgb(visualGuide.R, visualGuide.G, visualGuide.B) })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                visualGuide.R = dlg.Color.R; visualGuide.G = dlg.Color.G; visualGuide.B = dlg.Color.B;
            }
            GuideChanged();
        }

        /// <summary>The Visual Guide written for ZZ_Reload.lua (read when the game starts), then shown again.</summary>
        void GuideChanged()
        {
            try { visualGuide.Save(paths, Log); }
            catch (Exception ex) { Log(VisualGuide.Title + ": could not be saved: " + ex.Message); }
            RefreshGuide(paths.GameValid);
        }

        void RefreshGuide(bool ok)
        {
            if (guidePick == null) return;
            var ar = ScriptToggle.All.FirstOrDefault(t => t.Title == "Active Reload");
            bool on = ok && ar != null && ar.Installed(paths) && ar.On(paths);
            try { visualGuide = VisualGuide.Load(paths); } catch { visualGuide = new VisualGuide(); }
            bool custom = visualGuide.Mode == VisualGuide.Custom, enabled = !busy && on;
            guidePick.SelectedIndex = visualGuide.Mode;
            guidePick.Enabled = enabled;
            guidePick.Invalidate();
            guideName.ForeColor = enabled ? Palette.Bone : Palette.Muted;
            guideSwatch.Swatch = guideSlider.Fill = Color.FromArgb(visualGuide.R, visualGuide.G, visualGuide.B);
            guideSlider.Value = visualGuide.Strength;
            guideValue.Text = visualGuide.Strength + "%";
            guideSwatch.Visible = guideSlider.Visible = guideValue.Visible = custom;
            guideSwatch.Enabled = guideSlider.Enabled = enabled;
            guideSwatch.Invalidate();
            guideSlider.Invalidate();
        }

        static FlowLayoutPanel OptionRow(params Control[] parts)
        {
            var row = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = new Padding(0, 6, 0, 0) };
            row.Controls.AddRange(parts);
            return row;
        }

        LinkLabel AddLink(TableLayoutPanel t, int row, string text, string url)
        {
            var link = new LinkLabel
            {
                Text = text, AutoSize = true, Margin = new Padding(0, 8, 0, 0), LinkBehavior = LinkBehavior.HoverUnderline,
                LinkColor = Palette.Gold, ActiveLinkColor = Palette.GoldBright, VisitedLinkColor = Palette.Gold,
            };
            link.LinkClicked += (s, e) => OpenUrl(url);
            t.Controls.Add(link, 0, row);
            t.SetColumnSpan(link, 4);
            return link;
        }

        /// <summary>
        /// Lines up the option pickers (Play style, Upscaler) once the window is laid out at its real scale: the name before each
        /// is padded so they all start where the furthest one does, and they all take the widest one's width, except the
        /// short Off / DLSS / FSR picker, which leaves room for the render scale beside it.
        /// </summary>
        void AlignPickers()
        {
            var pickers = new[] { upscalerPick }.Concat(scriptPicks.Where(x => x != null)).Concat(new[] { guidePick }.Where(x => x != null)).ToList();
            if (pickers.Count < 2) return;
            int left = pickers.Max(pk => pk.Left), width = pickers.Where(pk => pk != upscalerPick).Select(pk => pk.Width).DefaultIfEmpty(0).Max();
            foreach (var pk in pickers)
            {
                int add = left - pk.Left;
                if (add > 0)
                {
                    var lead = pk.Parent.Controls[pk.Parent.Controls.GetChildIndex(pk) - 1];
                    lead.Margin = new Padding(lead.Margin.Left, lead.Margin.Top, lead.Margin.Right + add, lead.Margin.Bottom);
                }
                if (pk != upscalerPick) pk.MinimumSize = new Size(width, pk.MinimumSize.Height);
            }
        }

        /// <summary>The texture status gets the room Choose packs leaves in its column; past that it ends in "...".</summary>
        void FitTexStatus()
        {
            if (texRow == null || texPacks == null) return;
            var cols = texRow.GetColumnWidths();
            if (cols.Length < 2) return;
            int room = cols[1] - texPacks.Width - texPacks.Margin.Horizontal - texStatus.Margin.Horizontal;
            int want = TextRenderer.MeasureText(texStatus.Text, texStatus.Font, Size.Empty, LineLabel.Flags).Width + 2;
            var size = new Size(Math.Max(0, Math.Min(want, room)), texStatus.GetPreferredSize(Size.Empty).Height);
            if (texStatus.Size != size) texStatus.Size = size;
        }

        /// <summary>The window as tall as its content (cards, open log, notice), within the screen; LAUNCH stays at the bottom.</summary>
        void FitHeight()
        {
            if (root == null || !IsHandleCreated || WindowState != FormWindowState.Normal) return;
            int content = root.GetPreferredSize(new Size(root.ClientSize.Width, 0)).Height;
            int want = content + banner.Height + (notice.Visible ? notice.Height : 0);
            var area = Screen.FromControl(this).WorkingArea;
            int h = Math.Max(MinimumSize.Height - (Height - ClientSize.Height), Math.Min(want, area.Height - (Height - ClientSize.Height)));
            if (h == ClientSize.Height) return;
            ClientSize = new Size(ClientSize.Width, h);
            if (Bottom > area.Bottom) Top = Math.Max(area.Top, area.Bottom - Height);
        }

        // ---------------------------------------------------------------- state

        void RefreshStatus()
        {
            bool ok = paths.GameValid;
            gameStatus.Text = ok ? "Found " + Config.GameProcess + ".exe"
                                 : "Space Hulk: Deathwing - Enhanced Edition not found in this folder";
            gameStatus.ForeColor = ok ? Palette.Good : Palette.Bad;
            bool folderCardChanged = gameCard.Visible == ok;
            gameCard.Visible = !ok;
            gameToggle.Visible = ok;
            gameLine.Visible = ok && gameToggle.Expanded;
            if (folderCardChanged && IsHandleCreated) BeginInvoke(new Action(FitHeight));
            gamePath.Text = paths.Game;

            bool vrInstalled = settings.VrVersion.Length > 0 && File.Exists(paths.Injector);
            bool vrNewer = vrInstalled && vrLatest != null && vrLatest.Tag != settings.VrVersion;
            bool dlssNewer = ok && dlssLatest != null && Dlss.Installed(paths) && dlssLatest.Key != settings.DlssAsset;
            // FSR's package is only kept current once it is installed (it is downloaded the first time FSR is picked).
            bool fsrNewer = ok && fsrLatest != null && Fsr.Installed(paths) && fsrLatest.Key != settings.FsrAsset;
            bool uevrNewer = vrInstalled && vrLatest != null && vrLatest.Uevr.Key != settings.UevrAsset;
            int scriptsOff = 0;
            try { if (vrInstalled) scriptsOff = ScriptCheck.Check(paths, settings).Count; } catch (Exception) { } // status only
            vrStatus.Text = (vrInstalled ? "Installed: " + settings.VrVersion : "Not installed" + (vrLatest != null ? "   ·   latest: " + vrLatest.Tag : ""))
                          + (vrNewer ? "   ·   update available: " + vrLatest.Tag : "")
                          + (uevrNewer ? "   ·   UEVR update available" : "")
                          + (dlssNewer ? "   ·   DLSS update available" : "")
                          + (fsrNewer ? "   ·   FSR update available" : "")
                          + (scriptsOff > 0 ? "   ·   " + scriptsOff + (scriptsOff == 1 ? " script differs" : " scripts differ") + " from the release" : "");
            bool anyNewer = vrNewer || uevrNewer || dlssNewer || fsrNewer;
            vrStatus.ForeColor = anyNewer || scriptsOff > 0 ? Palette.GoldBright : Palette.Bone;
            vrUpdate.Primary = anyNewer || scriptsOff > 0;
            vrUpdate.Invalidate();
            // A collapsed VR card opens when an update is available: once per update per run, and not saved, so it stays
            // folded next time once there is nothing new.
            string pending = anyNewer ? vrLatest?.Tag + "|" + vrLatest?.Uevr?.Key + "|" + dlssLatest?.Key + "|" + (fsrNewer ? fsrLatest.Key : "") : null;
            if (pending != null && pending != expandedFor && vrCard.Collapsed)
            {
                expandedFor = pending;
                autoExpanding = true;
                try { vrCard.Collapsed = false; } finally { autoExpanding = false; }
            }

            RefreshUpscaler(ok);
            RefreshPakToggles(ok);
            RefreshScriptToggles(ok);
            RefreshSkipIntro(ok);
            RefreshLlod(ok);
            RefreshTextures(ok);
            RefreshHaptics(ok);

            foreach (var b in new[] { vrInstall, vrUpdate, llodInstall, llodUpdate, texInstall, texUpdate, hapticsInstall, hapticsUpdate, launch, launchFlat })
                b.Enabled = !busy && ok;
            // Shown once the installed VR release has the scripts' mode switch (FlatMode.Supported).
            bool flat = ok && FlatMode.Supported(paths);
            if (launchFlat.Visible != flat)
            {
                launchFlat.Visible = flat;
                launchRow.ColumnStyles[0] = new ColumnStyle(SizeType.Percent, flat ? 62 : 100);
                launchRow.ColumnStyles[1] = new ColumnStyle(SizeType.Percent, flat ? 38 : 0);
            }
            noticeButton.Enabled = !busy;
            gameBox.ReadOnly = busy;
            browse.Enabled = !busy;
            gameChange.Enabled = !busy;
        }

        /// <summary>The render scale picker's items in the mode's names ("DLAA   ·   100%" or "Native AA   ·   100%" ...).</summary>
        static string[] LevelItems(UpscalerMode mode) => Dlss.NamesFor(mode).Select((n, i) => n + "   ·   " + Dlss.Percents[i] + "%").ToArray();

        void RefreshUpscaler(bool ok)
        {
            bool installed = ok && Dlss.Installed(paths);
            var mode = installed ? Dlss.Mode(paths) : UpscalerMode.Off;
            bool on = mode != UpscalerMode.Off, noRtx = gpu == "";
            upscalerPick.SelectedIndex = (int)mode;
            upscalerPick.Enabled = !busy && installed;
            upscalerPick.Invalidate();
            // While off, the scale shows what DLSS or FSR (FSR when there is no RTX card) would start with.
            string sp = on ? Dlss.ScreenPercentage(paths) ?? Dlss.NativePercent : settings.DlssPercent;
            upscaleLevel.Items = LevelItems(on ? mode : noRtx ? UpscalerMode.Fsr : UpscalerMode.Dlss);
            upscaleLevel.SelectedIndex = Dlss.IndexOf(sp);
            upscaleLevel.Custom = sp + "%   (custom)";
            upscaleLevel.Enabled = !busy && on;
            upscaleLevel.Invalidate();
            bool fsrMissing = mode == UpscalerMode.Fsr && !Fsr.Installed(paths);
            bool bad = mode == UpscalerMode.Dlss && noRtx || fsrMissing;
            upscaleNote.Text = !installed ? "Not installed: Install or Update above adds it"
                             : mode == UpscalerMode.Dlss && noRtx ? "Needs an NVIDIA RTX card (none found): pick FSR"
                             : fsrMissing ? "AMD's FSR files are missing: pick FSR again"
                             : mode == UpscalerMode.Fsr ? "AMD FidelityFX Super Resolution"
                             : gpu ?? "";
            upscaleNote.ForeColor = bad ? Palette.Bad : Palette.BoneDim;
        }

        void RefreshPakToggles(bool ok)
        {
            for (int i = 0; i < PakToggle.Shown.Length; i++)
            {
                var t = PakToggle.Shown[i];
                bool installed = ok && t.Installed(paths);
                suppressToggle = true;
                pakChecks[i].Checked = installed && t.Enabled(paths);
                suppressToggle = false;
                pakChecks[i].Enabled = !busy && installed;
                pakNotes[i].Text = installed ? "" : t.Url != null ? "Not installed" : "Not installed: Install or Update above adds it";
            }
        }

        void RefreshScriptToggles(bool ok)
        {
            for (int i = 0; i < ScriptToggle.All.Length; i++)
            {
                var t = ScriptToggle.All[i];
                bool installed = ok && t.Installed(paths);
                if (scriptPicks[i] != null)
                {
                    scriptPicks[i].SelectedIndex = installed ? (t.On(paths) ? 0 : 1) : -1;
                    scriptPicks[i].Custom = "";
                    scriptPicks[i].Enabled = !busy && installed;
                    scriptPicks[i].Invalidate();
                }
                else
                {
                    suppressToggle = true;
                    scriptChecks[i].Checked = installed && t.On(paths);
                    suppressToggle = false;
                    scriptChecks[i].Enabled = !busy && installed;
                }
                scriptNotes[i].Text = installed ? "" : "Not installed: Install or Update above adds it";
            }
            RefreshGuide(ok);
        }

        void RefreshSkipIntro(bool ok)
        {
            bool found = ok && SkipIntro.Available(paths);
            suppressToggle = true;
            skipCheck.Checked = found && SkipIntro.On(paths);
            suppressToggle = false;
            skipCheck.Enabled = !busy && found;
            skipNote.Text = !ok || found ? "" : "SplashScreen.mp4 not found";
        }

        void RefreshLlod(bool ok)
        {
            List<FileInfo> files;
            try { files = llod.Files(paths); llodStatus.Text = llod.Describe(paths); }
            catch (Exception ex) { files = new List<FileInfo>(); llodStatus.Text = ex.Message; }
            string installed = Updates.InstalledLlod(files);
            bool newer = installed != null && llodLatest != null && Updates.CompareVersions(llodLatest, installed) > 0;
            if (newer) llodStatus.Text += "   ·   update available on Nexus: v" + llodLatest;
            llodStatus.ForeColor = newer ? Palette.GoldBright : Palette.Bone;
            llodUpdate.Primary = newer;
            llodUpdate.Invalidate();
            suppressToggle = true;
            llodCheck.Checked = files.Any(PakComponent.IsEnabled);
            suppressToggle = false;
            llodCheck.Enabled = !busy && ok && files.Count > 0;
        }

        void RefreshTextures(bool ok)
        {
            List<FileInfo> files;
            try { files = textures.Files(paths); } catch { files = new List<FileInfo>(); }
            files = files.OrderBy(f => TextureLabel(PakComponent.PakName(f.Name)), StringComparer.OrdinalIgnoreCase).ToList();
            var keys = files.Select(f => PakComponent.PakName(f.Name)).ToList();
            int on = files.Count(PakComponent.IsEnabled);

            var outdated = texNexus == null ? new Dictionary<string, Updates.NexusFile>(StringComparer.OrdinalIgnoreCase)
                : Updates.OutdatedTextures(files, texNexus, settings.ReadBuiltTextures()).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase);
            // A player still on the retired packs: the new packs they don't have yet are their update.
            var missing = texNexus == null ? new List<KeyValuePair<string, Updates.NexusFile>>() : Updates.MissingTextures(files, texNexus);
            var updates = outdated.Concat(missing).Select(kv => TextureLabel(kv.Key) + " " + kv.Value.Version).ToList();
            long bytes = files.Sum(f => f.Length);
            texStatus.Text = files.Count == 0 ? "Not installed"
                : on + "/" + files.Count + " Packs enabled, " + (bytes >= 1L << 30 ? Math.Round(bytes / (double)(1L << 30)) + " GB" : Util.Size(bytes))
                  + (updates.Count == 0 ? ""
                     : " - update available: " + (updates.Count <= 2 ? string.Join(", ", updates) : updates.Count + " packs"));
            texStatus.ForeColor = updates.Count > 0 ? Palette.GoldBright : Palette.Bone;
            texUpdate.Primary = updates.Count > 0;
            texUpdate.Invalidate();
            suppressToggle = true;
            texCheck.Checked = on > 0;
            texCheck.Enabled = !busy && ok && files.Count > 0;
            texPacks.Enabled = !busy && ok && files.Count > 0;

            texTree.BeginUpdate();
            if (texTree.Nodes.Count != keys.Count || keys.Where((k, i) => (string)texTree.Nodes[i].Tag != k).Any())
            {
                texTree.Nodes.Clear();
                foreach (var k in keys) texTree.Nodes.Add(new TreeNode { Tag = k, ToolTipText = k });
            }
            // An old pak and its new pack can share a label (990-VRTexturePackWeapons, 993-VRTextureWeapons): add the number.
            var labels = keys.Select(TextureLabel).ToList();
            for (int i = 0; i < labels.Count; i++)
                if (labels.Count(l => l.Equals(labels[i], StringComparison.OrdinalIgnoreCase)) > 1)
                    labels[i] += " (" + Regex.Match(keys[i], @"^\d+").Value + ")";
            for (int i = 0; i < files.Count; i++)
            {
                bool enabled = PakComponent.IsEnabled(files[i]);
                bool old = outdated.TryGetValue(keys[i], out var nf);
                texTree.Nodes[i].Text = labels[i] + "   " + Util.Size(files[i].Length) + (old ? "   ·   update: v" + nf.Version : "");
                texTree.Nodes[i].Checked = enabled;
                texTree.Nodes[i].ForeColor = old ? Palette.GoldBright : enabled ? Palette.Bone : Palette.Muted;
            }
            texTree.EndUpdate();
            suppressToggle = false;
            float sc = Ui.Scale;
            texPacks.ContentSize = new Size((int)(340 * sc), Math.Max(1, Math.Min(keys.Count, 16)) * texTree.ItemHeight + (int)(16 * sc));

            bool script = ok && File.Exists(paths.UserScript);
            var budget = script ? TextureBudget.Current(paths) : null;
            vramLevel.SelectedIndex = budget == null ? -1 : Array.IndexOf(TextureBudget.Presets, budget);
            vramLevel.Custom = script ? "Custom (user_script.txt)" : "";
            vramLevel.Enabled = !busy && script;
            vramLevel.Invalidate();
            vramNote.Text = script ? "" : "Install Space Hulk Deathwing VR first";
        }

        void RefreshHaptics(bool ok)
        {
            bool installed = Haptics.Installed(paths), on = Haptics.On(paths);
            bool newer = installed && hapticsLatest != null && hapticsLatest.Key != settings.HapticsAsset;
            bool noSdk = installed && !Haptics.SdkPresent(paths);
            bool noHooks = installed && !Haptics.HooksPresent(paths);
            // Installed and current: nothing to say next to the toggle.
            hapticsStatus.Text = !installed
                ? "Not installed" + (hapticsLatest != null ? "   ·   latest: " + Haptics.Version(hapticsLatest.Name) : "")
                : string.Join("   ·   ", new[]
                  {
                      newer ? "update available: " + Haptics.Version(hapticsLatest.Name) : null,
                      noSdk ? "ProTube SDK missing: press Update" : null,
                      noHooks ? "needs Space Hulk Deathwing VR 1.15 or later" : null,
                  }.Where(x => x != null));
            hapticsStatus.ForeColor = noHooks ? Palette.Bad : newer || noSdk ? Palette.GoldBright : Palette.Bone;
            hapticsUpdate.Primary = newer || noSdk;
            hapticsUpdate.Invalidate();
            suppressToggle = true;
            hapticsCheck.Checked = on;
            suppressToggle = false;
            hapticsCheck.Enabled = !busy && ok && installed;
        }

        /// <summary>990-VRTexturePackEnvironmentPart1_P.pak -> "Environment Part 1"; Nexus's "993 VRTextureWorld P.pak" -> "World"</summary>
        static string TextureLabel(string pak)
        {
            string s = Regex.Replace(Path.GetFileNameWithoutExtension(pak), "[_ ]P$", "", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"^\d+[- ]VRTexture(Pack)?", "", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, "(?<=[a-z])(?=[A-Z0-9])", " ");
            return s.Length == 0 ? pak : s;
        }

        void Log(string line)
        {
            if (InvokeRequired) { try { BeginInvoke(new Action(() => Log(line))); } catch (InvalidOperationException) { } return; }
            logBox.AppendText(DateTime.Now.ToString("HH:mm:ss") + "  " + line + Environment.NewLine);
        }

        void Progress(double f) => progress = f;

        bool Ready()
        {
            if (busy) return false;
            if (!paths.GameValid)
            {
                MessageBox.Show(this, "Set the game folder first: " + paths.ShippingExe + " was not found.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
            if (Util.GameRunning())
            {
                MessageBox.Show(this, "Close Space Hulk: Deathwing first.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
            return true;
        }

        void Run(string title, Action work, Action afterSuccess = null)
        {
            busy = true;
            progress = 0;
            RefreshStatus();
            Log("== " + title);
            Task.Run(() =>
            {
                string error = null;
                try { work(); }
                catch (UnauthorizedAccessException ex) { error = ex.Message + "\n\nRun the launcher as administrator."; }
                catch (Exception ex) { error = ex.Message; }
                if (IsDisposed) return;
                BeginInvoke(new Action(() =>
                {
                    busy = false;
                    progress = 0;
                    if (error != null)
                    {
                        Log("ERROR: " + error.Replace("\n\n", " "));
                        MessageBox.Show(this, error, title, MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                    else Log("Done.");
                    RefreshStatus();
                    if (error == null) afterSuccess?.Invoke();
                }));
            });
        }

        // ---------------------------------------------------------------- actions

        void Browse()
        {
            using (var dlg = new FolderBrowserDialog
            {
                Description = "Choose the Space Hulk Deathwing - Enhanced Edition folder (the one that holds SpaceHulkGame.exe).",
                SelectedPath = Directory.Exists(gameBox.Text) ? gameBox.Text : "",
            })
                if (dlg.ShowDialog(this) == DialogResult.OK) gameBox.Text = dlg.SelectedPath;
        }

        void VrInstall(bool update)
        {
            if (!Ready()) return;
            var p = paths;

            // Shift+Install: install release zips from disk instead of GitHub (offline, or testing a build before upload).
            if (!update && (ModifierKeys & Keys.Shift) != 0)
            {
                using (var dlg = new OpenFileDialog
                {
                    Title = "Choose " + Config.ProfileAsset + ", the UEVR zip, the DLSS zip and/or the FSR zip",
                    Filter = "Release zips (*.zip)|*.zip",
                    Multiselect = true,
                })
                {
                    if (dlg.ShowDialog(this) != DialogResult.OK) return;
                    var zips = dlg.FileNames;
                    Run("Install Space Hulk Deathwing VR from local files", () =>
                    {
                        string uevr = zips.FirstOrDefault(VrMod.IsUevrZip);
                        string dlss = zips.FirstOrDefault(z => z != uevr && Dlss.IsPackage(z));
                        string fsr = zips.FirstOrDefault(z => z != uevr && z != dlss && Fsr.IsPackage(z));
                        string profile = zips.FirstOrDefault(z => z != uevr && z != dlss && z != fsr);
                        if (profile == null && dlss == null && fsr == null) throw new Exception("Choose " + Config.ProfileAsset + ", the DLSS zip or the FSR zip.");
                        Func<string, string> key = z => z == null ? null : "local|" + Path.GetFileName(z) + "|" + new FileInfo(z).Length;
                        Setup.Install(p, settings, profile, uevr, "local", dlss, key(dlss), fsr, key(fsr), Log, Progress);
                        ScriptCheck.RemoveExtra(p, settings, Log);
                    });
                }
                return;
            }

            Run((update ? "Update" : "Install") + " Space Hulk Deathwing VR", () =>
            {
                Log("Checking github.com/" + Config.GitHubRepo + " ...");
                var r = VrMod.GetLatest(Config.GitHubRepo);
                var dlss = Dlss.GetPackage(Config.GitHubRepo);
                if (dlss == null) Log("No DLSS release (tag \"" + Dlss.ReleaseTag + "\") found; DLSS skipped.");
                // FSR's package only once it is installed (picking FSR downloads it the first time).
                var fsr = Fsr.Installed(p) ? Fsr.GetPackage(Config.GitHubRepo) : null;
                bool vrCurrent = update && r.Tag == settings.VrVersion && File.Exists(p.Injector);
                bool uevrCurrent = update && r.Uevr.Key == settings.UevrAsset && File.Exists(p.Injector);
                bool dlssCurrent = dlss == null || (update && dlss.Key == settings.DlssAsset && Dlss.Installed(p));
                bool fsrCurrent = fsr == null || (update && fsr.Key == settings.FsrAsset);
                // Edited or missing release scripts come back from the profile zip even when the release itself is current.
                var scripts = ScriptCheck.Check(p, settings);
                bool restore = vrCurrent && ScriptCheck.NeedsRelease(p, settings, scripts);
                if (vrCurrent && uevrCurrent && dlssCurrent && fsrCurrent && !restore)
                {
                    ScriptCheck.RemoveExtra(p, settings, Log);
                    Log("Already up to date (" + r.Tag + ", UEVR " + r.Uevr.Name + (dlss != null ? ", " + dlss.Name : "") + (fsr != null ? ", " + fsr.Name : "") + ").");
                    return;
                }
                var get = new List<VrMod.Asset>();
                if (!vrCurrent || restore) get.Add(r.Profile);
                if (!uevrCurrent) get.Add(r.Uevr);
                if (!dlssCurrent) get.Add(dlss);
                if (!fsrCurrent) get.Add(fsr);
                var zips = new Dictionary<VrMod.Asset, string>();
                try
                {
                    for (int i = 0; i < get.Count; i++)
                    {
                        var a = get[i];
                        Log("Downloading " + a.Name + " (" + Util.Size(a.Size) + ") ...");
                        double lo = i / (double)get.Count, span = 1.0 / get.Count;
                        zips[a] = VrMod.Download(p, a, f => Progress(lo + f * span));
                    }
                    Log("Installing " + string.Join(" + ", get.Select(a => a != r.Profile ? a.Name : vrCurrent ? r.Tag + " scripts" : r.Tag)) + " ...");
                    if (!vrCurrent || !uevrCurrent || !dlssCurrent || !fsrCurrent)
                        Setup.Install(p, settings,
                            vrCurrent ? null : zips[r.Profile], uevrCurrent ? null : zips[r.Uevr], r.Tag,
                            dlssCurrent ? null : zips[dlss], dlss?.Key,
                            fsrCurrent ? null : zips[fsr], fsr?.Key, Log, Progress);
                    if (!uevrCurrent) { settings.UevrAsset = r.Uevr.Key; settings.Save(); }
                    if (restore) ScriptCheck.Restore(p, settings, zips[r.Profile], Log);
                    ScriptCheck.RemoveExtra(p, settings, Log);
                }
                finally
                {
                    foreach (var z in zips.Values) try { File.Delete(z); } catch { }
                }
            });
        }

        /// <summary>Off / DLSS / FSR picked (index = UpscalerMode). FSR's package is downloaded here the first time.</summary>
        void UpscalerPicked(int index)
        {
            var mode = (UpscalerMode)index;
            var now = Dlss.Mode(paths);
            if (mode == now && (mode != UpscalerMode.Fsr || Fsr.Installed(paths))) return;
            if (!Ready()) { RefreshStatus(); return; }
            string problem =
                !Dlss.Installed(paths) ? "The upscaler comes with the VR mod: Install or Update it above first."
                : mode == UpscalerMode.Dlss && gpu == "" ? "DLSS needs an NVIDIA RTX graphics card, and none was found. Pick FSR instead."
                : mode == UpscalerMode.Fsr && !Dlss.SupportsFsr(paths) ? Fsr.NeedsNewerProxy
                : null;
            if (problem != null)
            {
                MessageBox.Show(this, problem, "Upscaler", MessageBoxButtons.OK, MessageBoxIcon.Information);
                RefreshStatus();
                return;
            }
            var p = paths;
            // DLSS <-> FSR keeps the render scale shown (a custom one too); from off, the last one picked.
            string percent = now != UpscalerMode.Off ? Dlss.ScreenPercentage(paths) ?? settings.DlssPercent : settings.DlssPercent;
            Run(mode == UpscalerMode.Off ? "Turn the upscaler off" : "Upscaler: " + Dlss.Name(mode), () =>
            {
                if (mode == UpscalerMode.Fsr) Fsr.Fetch(p, settings, Log, Progress);
                Dlss.Set(p, mode, percent, Log);
            });
        }

        void LevelPicked(int index)
        {
            settings.DlssPercent = Dlss.Percents[index];
            try { settings.Save(); } catch { }
            var mode = Dlss.Mode(paths);
            if (mode == UpscalerMode.Off) { RefreshStatus(); return; }
            if (!Ready()) { RefreshStatus(); return; }
            var p = paths;
            string percent = settings.DlssPercent;
            Run(Dlss.Name(mode) + " quality: " + Dlss.Label(percent, mode), () => Dlss.Set(p, mode, percent, Log));
        }

        void PakToggled(PakToggle t, ThemedCheckBox box)
        {
            if (suppressToggle) return;
            bool on = box.Checked;
            if (!Ready()) { RefreshStatus(); return; }
            var p = paths;
            Run((on ? "Enable " : "Disable ") + t.Title, () => t.SetEnabled(p, on, Log));
        }

        void ScriptToggled(ScriptToggle t, ThemedCheckBox box)
        {
            if (suppressToggle) return;
            bool on = box.Checked;
            if (!Ready()) { RefreshStatus(); return; }
            var p = paths;
            Run((on ? "Enable " : "Disable ") + t.Title, () => t.SetEnabled(p, on, Log));
        }

        void ScriptPicked(ScriptToggle t, int index)
        {
            if (!Ready()) { RefreshStatus(); return; }
            var p = paths;
            Run(t.Title + ": " + t.Choices[index], () => t.SetEnabled(p, index == 0, Log));
        }

        void SkipIntroToggled()
        {
            if (suppressToggle) return;
            bool on = skipCheck.Checked;
            if (!Ready()) { RefreshStatus(); return; }
            var p = paths;
            Run((on ? "Enable " : "Disable ") + SkipIntro.Title, () => SkipIntro.SetEnabled(p, on, Log));
        }

        void LlodToggled()
        {
            if (suppressToggle) return;
            bool on = llodCheck.Checked;
            if (!Ready()) { RefreshStatus(); return; }
            var p = paths;
            Run((on ? "Enable " : "Disable ") + llod.Name, () => llod.SetEnabled(p, on, Log));
        }

        void VramPicked(int index)
        {
            var preset = TextureBudget.Presets[index];
            if (!Ready()) { RefreshStatus(); return; }
            settings.TexturePreset = preset.Name;
            try { settings.Save(); } catch { }
            var p = paths;
            Run("Video memory: " + preset.Label, () => TextureBudget.Set(p, preset, Log));
        }

        void TexturesToggled()
        {
            if (suppressToggle) return;
            bool on = texCheck.Checked;
            if (!Ready()) { RefreshStatus(); return; }
            var p = paths;
            Run((on ? "Enable " : "Disable ") + textures.Name, () => textures.SetEnabled(p, on, Log));
        }

        void TextureChecked(object sender, TreeViewEventArgs e)
        {
            if (suppressToggle || e.Action == TreeViewAction.Unknown) return;
            bool on = e.Node.Checked;
            if (!Ready()) { RefreshStatus(); return; }
            var p = paths;
            string pak = (string)e.Node.Tag;
            Run((on ? "Enable " : "Disable ") + TextureLabel(pak) + " textures", () => textures.SetEnabled(p, on, Log, new[] { pak }));
        }

        void HapticsInstall(bool update)
        {
            if (!Ready()) return;
            var p = paths;

            // Shift+Install: install a package zip from disk (testing a build before upload).
            if (!update && (ModifierKeys & Keys.Shift) != 0)
            {
                using (var dlg = new OpenFileDialog { Title = "Choose the " + Haptics.Title + " zip", Filter = "Package zip (*.zip)|*.zip" })
                {
                    if (dlg.ShowDialog(this) != DialogResult.OK) return;
                    string zip = dlg.FileName;
                    Run("Install " + Haptics.Title + " from a local file", () =>
                    {
                        string sdk = GetSdk(p);
                        try { Haptics.Install(p, settings, zip, "local|" + Path.GetFileName(zip) + "|" + new FileInfo(zip).Length, sdk, Log); }
                        finally { if (sdk != null) try { File.Delete(sdk); } catch { } }
                    });
                }
                return;
            }

            Run((update ? "Update " : "Install ") + Haptics.Title, () =>
            {
                Log("Checking github.com/" + Config.GitHubRepo + " ...");
                var a = Haptics.GetPackage(Config.GitHubRepo)
                    ?? throw new Exception("No " + Haptics.Title + " release (tag \"" + Haptics.ReleaseTag + "\") at github.com/" + Config.GitHubRepo + " yet.");
                if (update && a.Key == settings.HapticsAsset && Haptics.Installed(p) && Haptics.SdkPresent(p))
                {
                    Log("Already up to date (" + a.Name + ").");
                    return;
                }
                Log("Downloading " + a.Name + " (" + Util.Size(a.Size) + ") ...");
                string zip = VrMod.Download(p, a, f => Progress(f * 0.8)), sdk = null;
                try
                {
                    Updates.Verify(zip, a.Digest);
                    sdk = GetSdk(p);
                    Haptics.Install(p, settings, zip, a.Key, sdk, Log);
                }
                finally
                {
                    try { File.Delete(zip); } catch { }
                    if (sdk != null) try { File.Delete(sdk); } catch { }
                }
            });
        }

        /// <summary>The ProTube SDK from ProTubeVR's GitHub, or null when that fails (bHaptics still installs).</summary>
        string GetSdk(GamePaths p)
        {
            try
            {
                Log("Downloading " + Haptics.SdkName + " from ProTubeVR's GitHub ...");
                return Haptics.DownloadSdk(p, f => Progress(0.8 + f * 0.2));
            }
            catch (Exception ex)
            {
                Log("Could not get " + Haptics.SdkName + ": " + ex.Message);
                return null;
            }
        }

        void HapticsToggled()
        {
            if (suppressToggle) return;
            bool on = hapticsCheck.Checked;
            if (!Ready()) { RefreshStatus(); return; }
            var p = paths;
            Run((on ? "Enable " : "Disable ") + Haptics.Title, () => Haptics.SetEnabled(p, on, Log));
        }

        void SelfUpdate()
        {
            if (busy || launcherUpdate == null) return;
            var r = launcherUpdate;
            var p = paths;
            Run("Update the launcher to " + r.Version.ToString(2), () => Updates.ReplaceSelf(p, r, Log, Progress), Close);
        }

        void NexusInstall(PakComponent c, string url, bool update)
        {
            if (!Ready()) return;
            OpenUrl(url);
            using (var dlg = new OpenFileDialog
            {
                Title = update ? "Update " + c.Name + ": choose the new files you downloaded from Nexus"
                               : "Install " + c.Name + ": choose the files you downloaded from Nexus (" + c.PickHint + ")",
                Filter = "Mod archives and paks (*.7z;*.zip;*.rar;*.pak)|*.7z;*.zip;*.rar;*.pak|All files (*.*)|*.*",
                Multiselect = true,
                InitialDirectory = DownloadsFolder(),
            })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                if (!Ready()) return;
                var files = dlg.FileNames.ToList();
                var p = paths;
                Run((update ? "Update " : "Install ") + c.Name, () => c.Install(p, files, update, Log, Progress),
                    c == textures ? new Action(OfferTextureCleanup) : null);
            }
        }

        /// <summary>
        /// After a texture Install/Update: the retired paks that the installed new packs now fully replace, if any, are listed
        /// and deleted only on Yes. Only the known retired names are ever offered (Updates.RemovableTextures).
        /// </summary>
        void OfferTextureCleanup()
        {
            List<FileInfo> old;
            try { old = Updates.RemovableTextures(textures.Files(paths)); } catch { return; }
            if (old.Count == 0) return;
            string msg = "The new texture packs you installed replace these old ones:\n\n" + string.Join("\n", old.Select(f => f.Name)) +
                         "\n\nDelete them (" + Util.Size(old.Sum(f => f.Length)) + ")? This can't be undone.";
            if (MessageBox.Show(this, msg, "Old texture packs", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            {
                Log("Kept the old texture packs: " + old.Count + " pak" + (old.Count == 1 ? "" : "s") + ".");
                return;
            }
            if (!Ready()) return;
            var names = old.Select(f => f.Name).ToList();
            var p = paths;
            Run("Remove old texture packs", () => Updates.RemoveTextures(textures.Files(p), names, Log));
        }

        GuideForm guide;

        /// <summary>The controls guide in its own window, beside the launcher; a second click brings it to the front.</summary>
        void ShowGuide()
        {
            if (guide == null || guide.IsDisposed)
            {
                guide = new GuideForm();
                guide.Show(this);
                return;
            }
            if (guide.WindowState == FormWindowState.Minimized) guide.WindowState = FormWindowState.Normal;
            guide.Activate();
        }

        void Launch()
        {
            if (busy || !paths.GameValid) return;
            var p = paths;
            Run("Launch in VR", () => Launcher.LaunchVr(p, settings, Log));
        }

        void LaunchFlat()
        {
            if (busy || !paths.GameValid) return;
            var p = paths;
            Run("Launch flatscreen", () => Launcher.LaunchFlat(p, settings, Log));
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (busy && e.CloseReason == CloseReason.UserClosing &&
                MessageBox.Show(this, "Something is still running. Close anyway? A half-finished install may need to be repeated.",
                    Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                e.Cancel = true;
            base.OnFormClosing(e);
        }

        // ---------------------------------------------------------------- helpers

        static void OpenUrl(string url)
        {
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out string path);

        static string DownloadsFolder()
        {
            try
            {
                if (SHGetKnownFolderPath(new Guid("374DE290-123F-4565-9164-39C4925E467B"), 0, IntPtr.Zero, out var path) == 0) return path;
            }
            catch { }
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        }
    }

    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            if (args.Length == 3 && args[0] == Launcher.CloseInjectorArg)
            {
                try { Launcher.CloseInjectorAfterGame(int.Parse(args[1]), int.Parse(args[2])); } catch { }
                return;
            }
            if (args.Length == 3 && args[0] == Launcher.FlatRestoreArg)
            {
                try { Launcher.FlatRestoreAfterGame(int.Parse(args[1]), args[2]); } catch { }
                return;
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }
}
