using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows.Forms;

// A pack describes artwork and timings only. It never supplies executable code.
internal sealed class PetFrame
{
    public string image { get; set; }
    public int x { get; set; }
    public int y { get; set; }
    public int width { get; set; }
    public int height { get; set; }
    public int duration { get; set; }
    public int offsetX { get; set; }
    public int offsetY { get; set; }
}

internal sealed class PetDefinition
{
    public int version { get; set; }
    public string id { get; set; }
    public string name { get; set; }
    public string nameEn { get; set; }
    public string description { get; set; }
    public string descriptionEn { get; set; }
    public string author { get; set; }
    public string license { get; set; }
    public string preview { get; set; }
    public string rendering { get; set; }
    public int baseWidth { get; set; }
    public int baseHeight { get; set; }
    public int anchorX { get; set; }
    public int anchorY { get; set; }
    public Dictionary<string, PetFrame[]> actions { get; set; }
    public Dictionary<string, string[]> lines { get; set; }
    internal string Root, Adapter;
    internal bool BuiltIn;
    internal string DisplayName { get { return L10n.Language == "en" && !string.IsNullOrEmpty(nameEn) ? nameEn : name; } }
    internal string Description { get { return L10n.Language == "en" && !string.IsNullOrEmpty(descriptionEn) ? descriptionEn : description ?? ""; } }
}

internal sealed class PetCatalog
{
    internal readonly string UserRoot;
    private readonly string appRoot;
    private readonly List<PetDefinition> characters = new List<PetDefinition>();
    internal readonly List<string> Errors = new List<string>();
    internal PetCatalog(string appRoot, string userRoot) { this.appRoot = appRoot; UserRoot = userRoot; Refresh(); }
    internal IList<PetDefinition> All { get { return characters.AsReadOnly(); } }
    internal PetDefinition Find(string id) { return characters.Find(p => p.id == id); }

    internal void Refresh()
    {
        characters.Clear(); Errors.Clear();
        // Existing renderers stay as adapters, preserving their pixel and continuous motion.
        characters.Add(new PetDefinition { id = "pixel-cat", name = "像素猫咪", nameEn = "Pixel cat", description = "机灵的小伙伴，喜欢摸摸和玩球。", descriptionEn = "A bright companion who loves pets and play.", BuiltIn = true, Adapter = "cat", Root = appRoot, baseWidth = 128, baseHeight = 100 });
        characters.Add(new PetDefinition { id = "reference-dog", name = "九千岁", nameEn = "Jiu Qian Sui", description = "你的奶油色法斗，保留原有外观和专属互动。", descriptionEn = "Your cream French bulldog, with its own artwork and interactions.", BuiltIn = true, Adapter = "dog", Root = appRoot, baseWidth = 112, baseHeight = 112 });
        Scan(Path.Combine(appRoot, "Assets", "characters"), true);
        Scan(UserRoot, false);
    }

    private void Scan(string root, bool builtIn)
    {
        if (!Directory.Exists(root)) return;
        string[] directories;
        try { directories = Directory.GetDirectories(root); }
        catch (Exception ex) { Errors.Add(root + ": " + ex.Message); return; }
        foreach (string directory in directories.OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            if (Path.GetFileName(directory).StartsWith(".")) continue;
            try
            {
                PetDefinition definition = Load(directory);
                if (Find(definition.id) != null) throw new InvalidDataException(L10n.T("角色 ID 已存在：") + definition.id);
                definition.BuiltIn = builtIn; characters.Add(definition);
            }
            catch (Exception ex) { Errors.Add(Path.GetFileName(directory) + ": " + ex.Message); }
        }
    }

    internal static string SafePath(string root, string relative)
    {
        if (string.IsNullOrWhiteSpace(relative) || relative.IndexOf(':') >= 0 || relative.IndexOf('\0') >= 0 || Path.IsPathRooted(relative)) throw new InvalidDataException(L10n.T("角色包包含无效路径。"));
        string[] parts = relative.Replace('\\', '/').Split('/');
        if (parts.Any(p => p == ".." || p == "." || p.Length == 0 || p.EndsWith(".") || p.EndsWith(" ") || p.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)) throw new InvalidDataException(L10n.T("角色包包含无效路径。"));
        string prefix = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        string path = Path.GetFullPath(Path.Combine(root, relative));
        if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException(L10n.T("角色包包含无效路径。"));
        string current = path;
        while (current.Length >= prefix.Length)
        {
            if ((File.Exists(current) || Directory.Exists(current)) && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException(L10n.T("角色包不支持链接文件。"));
            current = Path.GetDirectoryName(current);
        }
        if (Directory.Exists(root) && (File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException(L10n.T("角色包不支持链接文件。"));
        return path;
    }

    internal static PetDefinition Load(string root)
    {
        string manifest = SafePath(root, "character.json");
        if (!File.Exists(manifest)) throw new InvalidDataException(L10n.T("缺少 character.json。"));
        if (new FileInfo(manifest).Length > 131072) throw new InvalidDataException(L10n.T("角色配置过大。"));
        var serializer = new JavaScriptSerializer { MaxJsonLength = 131072, RecursionLimit = 32 };
        PetDefinition p;
        try { p = serializer.Deserialize<PetDefinition>(File.ReadAllText(manifest)); }
        catch (Exception ex) { throw new InvalidDataException(L10n.T("角色配置无法解析：") + ex.Message); }
        if (p == null || p.version != 1 || p.id == null || !Regex.IsMatch(p.id, "^[a-z0-9][a-z0-9-]{1,63}$")) throw new InvalidDataException(L10n.T("角色版本或 ID 无效。"));
        if (string.IsNullOrWhiteSpace(p.name) || p.name.Length > 64 || (p.nameEn ?? "").Length > 64 || (p.description ?? "").Length > 512 || (p.descriptionEn ?? "").Length > 512 || (p.author ?? "").Length > 128 || (p.license ?? "").Length > 256) throw new InvalidDataException(L10n.T("角色名称或描述无效。"));
        if (p.baseWidth < 16 || p.baseHeight < 16 || p.baseWidth > 1024 || p.baseHeight > 1024 || p.anchorX < 0 || p.anchorX > p.baseWidth || p.anchorY < 0 || p.anchorY > p.baseHeight) throw new InvalidDataException(L10n.T("角色尺寸或脚底锚点无效。"));
        if (p.rendering != "pixel" && p.rendering != "smooth") throw new InvalidDataException(L10n.T("rendering 必须为 pixel 或 smooth。"));
        if (p.actions == null || p.actions.Count > 32 || !p.actions.ContainsKey("idle") || p.actions["idle"] == null || p.actions["idle"].Length == 0) throw new InvalidDataException(L10n.T("角色缺少待机动作。"));
        p.Root = Path.GetFullPath(root);
        var images = new Dictionary<string, Size>(StringComparer.OrdinalIgnoreCase);
        int totalFrames = 0; long pixels = 0;
        Action<string> validateImage = relative => {
            if (relative == null || !relative.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException(L10n.T("角色图片必须为 PNG。"));
            string path = SafePath(root, relative);
            if (images.ContainsKey(relative)) return;
            if (!File.Exists(path)) throw new InvalidDataException(L10n.T("缺少角色图片：") + relative);
            if (new FileInfo(path).Length > 16777216 || images.Count >= 48) throw new InvalidDataException(L10n.T("角色包超出大小限制。"));
            // Read IHDR before GDI+ decodes, so oversized headers cannot allocate
            // an unbounded bitmap before the dimension limit is checked.
            byte[] header = new byte[24];
            using (var input = File.OpenRead(path)) if (input.Read(header, 0, header.Length) != header.Length) throw new InvalidDataException(L10n.T("角色图片无法读取：") + relative);
            byte[] signature = { 137, 80, 78, 71, 13, 10, 26, 10 };
            if (!header.Take(8).SequenceEqual(signature) || header[8] != 0 || header[9] != 0 || header[10] != 0 || header[11] != 13 || header[12] != 73 || header[13] != 72 || header[14] != 68 || header[15] != 82) throw new InvalidDataException(L10n.T("角色图片无法读取：") + relative);
            uint headerWidth = ((uint)header[16] << 24) | ((uint)header[17] << 16) | ((uint)header[18] << 8) | header[19];
            uint headerHeight = ((uint)header[20] << 24) | ((uint)header[21] << 16) | ((uint)header[22] << 8) | header[23];
            if (headerWidth == 0 || headerHeight == 0 || headerWidth > 4096 || headerHeight > 4096) throw new InvalidDataException(L10n.T("请使用带透明通道、边长不超过 4096 的 PNG。"));
            using (var bitmap = new Bitmap(path))
            {
                bool alpha = Image.IsAlphaPixelFormat(bitmap.PixelFormat) || bitmap.Palette.Entries.Any(c => c.A < 255);
                if (bitmap.RawFormat.Guid != ImageFormat.Png.Guid || bitmap.Width > 4096 || bitmap.Height > 4096 || bitmap.Width < 1 || bitmap.Height < 1 || !alpha) throw new InvalidDataException(L10n.T("请使用带透明通道、边长不超过 4096 的 PNG。"));
                pixels += (long)bitmap.Width * bitmap.Height;
                if (pixels > 32000000) throw new InvalidDataException(L10n.T("角色包超出大小限制。"));
                images.Add(relative, bitmap.Size);
            }
        };
        foreach (var action in p.actions)
        {
            if (!Regex.IsMatch(action.Key, "^[a-z][a-z-]{0,31}$") || action.Value == null || action.Value.Length == 0 || action.Value.Length > 256) throw new InvalidDataException(L10n.T("角色动作配置无效。"));
            foreach (var frame in action.Value)
            {
                if (++totalFrames > 1024 || frame == null || frame.duration < 30 || frame.duration > 10000) throw new InvalidDataException(L10n.T("角色帧时长须为 30–10000 毫秒。"));
                validateImage(frame.image);
                Size size = images[frame.image];
                if (frame.width == 0 && frame.height == 0 && frame.x == 0 && frame.y == 0) { frame.width = size.Width; frame.height = size.Height; }
                if (frame.x < 0 || frame.y < 0 || frame.width < 1 || frame.height < 1 || (long)frame.x + frame.width > size.Width || (long)frame.y + frame.height > size.Height) throw new InvalidDataException(L10n.T("角色图集帧超出图片范围。"));
                // Every pose uses one canvas; never stretch individual silhouettes to fit.
                if (frame.offsetX < 0 || frame.offsetY < 0 || (long)frame.offsetX + frame.width > p.baseWidth || (long)frame.offsetY + frame.height > p.baseHeight) throw new InvalidDataException(L10n.T("动作帧超出基准画布范围。"));
            }
        }
        if (!string.IsNullOrEmpty(p.preview)) validateImage(p.preview);
        if (p.lines != null && (p.lines.Count > 32 || p.lines.Any(l => l.Value == null || l.Value.Length > 16 || l.Value.Any(t => t == null || t.Length > 160)))) throw new InvalidDataException(L10n.T("角色台词配置无效。"));
        return p;
    }

    internal PetDefinition Import(string source)
    {
        Directory.CreateDirectory(UserRoot);
        string staging = Path.Combine(UserRoot, ".import-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            long bytes = 0; int count = 0;
            if (Directory.Exists(source))
            {
                CopyFolder(source, staging, source, ref count, ref bytes);
            }
            else
            {
                if (!File.Exists(source) || new FileInfo(source).Length > 50331648) throw new InvalidDataException(L10n.T("角色包超出大小限制。"));
                using (var archive = ZipFile.OpenRead(source))
                {
                    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var entry in archive.Entries)
                    {
                        string name = entry.FullName.Replace('\\', '/').TrimEnd('/');
                        if (name.Length == 0) continue;
                        string destination = SafePath(staging, name);
                        if (!seen.Add(name) || ((entry.ExternalAttributes >> 16) & 0xF000) == 0xA000 || (entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0) throw new InvalidDataException(L10n.T("角色包包含重复路径或链接。"));
                        if (entry.FullName.EndsWith("/")) { if (++count > 96) throw new InvalidDataException(L10n.T("角色包超出大小限制。")); Directory.CreateDirectory(destination); continue; }
                        CheckFile(name, entry.Length, ref count, ref bytes);
                        Directory.CreateDirectory(Path.GetDirectoryName(destination));
                        using (var input = entry.Open()) using (var output = File.Create(destination))
                        {
                            byte[] buffer = new byte[81920]; int read; long written = 0;
                            while ((read = input.Read(buffer, 0, buffer.Length)) > 0) { written += read; if (written > entry.Length || written > 16777216) throw new InvalidDataException(L10n.T("角色包超出大小限制。")); output.Write(buffer, 0, read); }
                            if (written != entry.Length) throw new InvalidDataException(L10n.T("角色包文件不完整。"));
                        }
                    }
                }
            }
            string packRoot = staging;
            if (!File.Exists(Path.Combine(packRoot, "character.json")))
            {
                string[] dirs = Directory.GetDirectories(packRoot);
                if (dirs.Length == 1 && Directory.GetFiles(packRoot).Length == 0) packRoot = dirs[0];
            }
            PetDefinition p = Load(packRoot);
            if (Find(p.id) != null || Directory.Exists(Path.Combine(UserRoot, p.id))) throw new InvalidDataException(L10n.T("角色 ID 已存在：") + p.id);
            string final = Path.Combine(UserRoot, p.id);
            Directory.Move(packRoot, final); // Commit only a fully validated pack; never overwrite.
            Refresh();
            return Find(p.id);
        }
        finally { if (Directory.Exists(staging)) Directory.Delete(staging, true); }
    }

    private static void CheckFile(string name, long length, ref int count, ref long bytes)
    {
        string extension = Path.GetExtension(name).ToLowerInvariant();
        if (extension != ".png" && extension != ".json" && extension != ".txt" && extension != ".md") throw new InvalidDataException(L10n.T("角色包只支持 PNG、JSON 和说明文件。"));
        bytes += length;
        if (++count > 96 || length > 16777216 || bytes > 50331648) throw new InvalidDataException(L10n.T("角色包超出大小限制。"));
    }

    private static void CopyFolder(string folder, string target, string root, ref int count, ref long bytes)
    {
        if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException(L10n.T("角色包不支持链接文件。"));
        if (folder.Substring(root.Length).Split(Path.DirectorySeparatorChar).Length > 8) throw new InvalidDataException(L10n.T("角色包包含无效路径。"));
        foreach (string file in Directory.GetFiles(folder))
        {
            string relative = file.Substring(root.TrimEnd(Path.DirectorySeparatorChar).Length + 1);
            string destination = SafePath(target, relative);
            SafePath(root, relative);
            CheckFile(relative, new FileInfo(file).Length, ref count, ref bytes);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)); File.Copy(file, destination);
        }
        foreach (string child in Directory.GetDirectories(folder))
        {
            if (++count > 96) throw new InvalidDataException(L10n.T("角色包超出大小限制。"));
            CopyFolder(child, target, root, ref count, ref bytes);
        }
    }
}

// All custom poses use a shared canvas, a shared anchor, and elapsed time.
internal sealed class PetAnimator : IDisposable
{
    internal readonly PetDefinition Definition;
    private readonly Dictionary<string, Bitmap> images = new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);
    private string action = "idle";
    private double started, nextIdle = 3;
    private bool reduced, quiet, dragging;
    private int reminder, idleIndex;
    private PetFrame lastFrame, previousFrame;
    private double transitionStarted;
    private double nextLook;
    private bool dirty = true;
    internal string CurrentAction { get { return action; } }
    internal PetAnimator(PetDefinition definition)
    {
        Definition = definition;
        if (definition.Adapter != null) return;
        try
        {
            foreach (var frame in definition.actions.Values.SelectMany(a => a))
                if (!images.ContainsKey(frame.image)) using (var source = new Bitmap(PetCatalog.SafePath(definition.Root, frame.image))) images.Add(frame.image, new Bitmap(source));
        }
        catch { Dispose(); throw; }
    }

    internal bool Play(string value, double now)
    {
        if (dragging || reminder != 0) return false;
        if (!Has(value)) value = "idle";
        if (value == action && value != "idle") return true; // Don't accumulate or restart repeated input.
        action = value; started = now; nextIdle = now + 4; dirty = true;
        return true;
    }
    private bool Has(string value) { return Definition.actions != null && Definition.actions.ContainsKey(value); }
    internal void LookToward(double horizontal, double now)
    {
        if (quiet || dragging || reminder != 0 || action != BaseAction || now < nextLook) return;
        string direction = horizontal < 0 ? "look-left" : "look-right";
        Play(Has(direction) ? direction : "look", now); nextLook = now + 2.5;
    }
    private string BaseAction { get { return dragging && Has("drag") ? "drag" : reminder == 1 && Has("stand") ? "stand" : reminder == 2 && Has("sit") ? "sit" : quiet && Has("rest") ? "rest" : "idle"; } }
    internal void Configure(bool reduce, bool lowActivity, bool drag, int due, double now)
    {
        if (reduced != reduce || quiet != lowActivity || dragging != drag || reminder != due)
        {
            reduced = reduce; quiet = lowActivity; dragging = drag; reminder = due;
            action = BaseAction; started = now; nextIdle = now + (quiet ? 12 : 3); dirty = true;
        }
    }
    internal void Advance(double now)
    {
        if (Definition.Adapter != null || dragging || reminder != 0) return;
        if (action != BaseAction && now - started >= Math.Min(4, Definition.actions[action].Sum(f => f.duration) / 1000.0)) { action = BaseAction; started = now; nextIdle = now + (quiet ? 12 : 3.5); dirty = true; }
        if (!reduced && !quiet && action == "idle" && now >= nextIdle)
        {
            string[] idle = { "blink", "look", "greet" };
            Play(idle[idleIndex++ % idle.Length], now); nextIdle = now + 4;
        }
    }
    internal bool HasVisualChange(double now) { return dirty || (!reduced && (now - transitionStarted < .14 || Definition.actions[action].Length > 1)); }
    internal void Draw(Graphics g, Rectangle bounds, double now)
    {
        if (Definition.Adapter != null) return;
        dirty = false;
        PetFrame[] frames = Definition.actions.ContainsKey(action) ? Definition.actions[action] : Definition.actions["idle"];
        double elapsed = Math.Max(0, (now - started) * 1000);
        int index = reduced && reminder != 0 ? frames.Length - 1 : 0;
        if (!reduced)
        {
            double total = frames.Sum(f => f.duration);
            if (action == "idle" || action == "rest") elapsed %= total;
            for (; index < frames.Length - 1 && elapsed >= frames[index].duration; index++) elapsed -= frames[index].duration;
        }
        PetFrame current = frames[index];
        if (!object.ReferenceEquals(lastFrame, current)) { previousFrame = lastFrame; lastFrame = current; transitionStarted = now; }
        double blend = reduced || dragging ? 1 : Math.Min(1, Math.Max(0, now - transitionStarted) / .14);
        if (previousFrame != null && blend < 1) DrawFrame(g, bounds, previousFrame, (float)(1 - blend));
        DrawFrame(g, bounds, current, previousFrame == null ? 1 : (float)blend);
    }
    private void DrawFrame(Graphics g, Rectangle bounds, PetFrame frame, float opacity)
    {
        if (opacity <= 0 || bounds.Width <= 0 || bounds.Height <= 0) return;
        float scale = Math.Min(bounds.Width / (float)Definition.baseWidth, bounds.Height / (float)Definition.baseHeight);
        float footX = bounds.Left + bounds.Width * .5f;
        float footY = bounds.Top + bounds.Height * .94f;
        var destination = new RectangleF(footX + (frame.offsetX - Definition.anchorX) * scale, footY + (frame.offsetY - Definition.anchorY) * scale, frame.width * scale, frame.height * scale);
        g.InterpolationMode = Definition.rendering == "pixel" ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = Definition.rendering == "pixel" ? PixelOffsetMode.Half : PixelOffsetMode.HighQuality;
        if (opacity >= 1)
        {
            // Opaque poses need neither a color matrix nor GDI+'s parallelogram path.
            g.DrawImage(images[frame.image], destination, new RectangleF(frame.x, frame.y, frame.width, frame.height), GraphicsUnit.Pixel);
            return;
        }
        using (var attributes = new ImageAttributes())
        {
            attributes.SetWrapMode(WrapMode.Clamp);
            if (opacity < 1) attributes.SetColorMatrix(new ColorMatrix { Matrix33 = opacity });
            var points = new[] { new PointF(destination.Left, destination.Top), new PointF(destination.Right, destination.Top), new PointF(destination.Left, destination.Bottom) };
            g.DrawImage(images[frame.image], points, new RectangleF(frame.x, frame.y, frame.width, frame.height), GraphicsUnit.Pixel, attributes);
        }
    }
    public void Dispose() { foreach (var image in images.Values) image.Dispose(); images.Clear(); }
}

internal static class PetDockGeometry
{
    internal static double EaseOut(double time)
    {
        // cubic-bezier(.23, 1, .32, 1), shared with the main panel's --ease-out.
        double low = 0, high = 1;
        for (int i = 0; i < 18; i++) { double t = (low + high) * .5, u = 1 - t; double x = 3 * u * u * t * .23 + 3 * u * t * t * .32 + t * t * t; if (x < time) low = t; else high = t; }
        double solved = (low + high) * .5; return 1 - Math.Pow(1 - solved, 3);
    }
    internal static int Side(Rectangle window, Rectangle area, int threshold)
    {
        if (window.Left <= area.Left + threshold) return -1;
        if (window.Right >= area.Right - threshold) return 1;
        return 0;
    }
    internal static Point Expanded(Point location, Size size, Rectangle area, int side)
    {
        return new Point(side < 0 ? area.Left : side > 0 ? area.Right - size.Width : Math.Max(area.Left, Math.Min(area.Right - size.Width, location.X)), Math.Max(area.Top, Math.Min(area.Bottom - size.Height, location.Y)));
    }
    internal static Point Collapsed(Point expanded, Size size, Rectangle area, int side)
    {
        int visible = Math.Max(36, (int)Math.Ceiling(size.Width * .45));
        return new Point(side < 0 ? area.Left - size.Width + visible : area.Right - visible, expanded.Y);
    }
}

// Preview owns its own renderers and clock. It has no reference to reminder actions.
internal sealed class PetPreview : Control
{
    private readonly Timer timer = new Timer { Interval = 15 };
    private readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
    internal Func<double> AnimationTimeSource { get; set; }
    private double Now { get { return AnimationTimeSource == null ? clock.Elapsed.TotalSeconds : AnimationTimeSource(); } }
    private PixelCatAtlas cat;
    private ReferenceDogSprites dog;
    private PetAnimator animator;
    private PixelCatMotion motion = new PixelCatMotion(42);
    private string adapter;
    private string catInteraction;
    private double catInteractionStarted;
    internal PetPreview()
    {
        DoubleBuffered = true; BackColor = Color.FromArgb(241, 246, 243);
        timer.Tick += (_, __) => { if (!Visible) return; double now = Now; motion.Advance(now); if (animator != null) animator.Advance(now); Invalidate(); };
        timer.Start();
    }
    internal void Select(PetDefinition definition)
    {
        PetAnimator next = definition.Adapter == null ? new PetAnimator(definition) : null;
        if (animator != null) animator.Dispose(); animator = next; adapter = definition.Adapter;
        if (adapter == "cat" && cat == null) cat = PixelCatAtlas.TryLoad(AppDomain.CurrentDomain.BaseDirectory);
        if (adapter == "dog" && dog == null) dog = ReferenceDogSprites.TryLoad(AppDomain.CurrentDomain.BaseDirectory);
        if (adapter == "dog" && dog == null) throw new InvalidDataException(L10n.T("缺少角色图片：") + "Assets/dog_reference/dog-atlas.png");
        motion = new PixelCatMotion(42) { Canine = adapter == "dog", Expressive = adapter == "cat" };
        catInteraction = null;
        motion.Preview(PixelCatMotion.Action.Rest, Now);
        motion.Configure(PixelCatPreferences.ReducedMotion, false, Now);
        if (dog != null) dog.ResetLive();
        Invalidate();
    }
    internal void Play(string action)
    {
        double now = Now;
        if (animator != null) animator.Play(action, now);
        else if (adapter == "dog" && dog != null)
        {
            if (action == "stand" || action == "sit") dog.BeginPosture(action == "stand" ? 1 : 2, now);
            else dog.CancelPosture(now);
            if (action == "feed" || action == "play" || action == "pet") dog.Interact(action == "feed" ? DogInteraction.Treat : action == "play" ? DogInteraction.Play : DogInteraction.Pet, now);
            motion.Preview(action == "stand" ? PixelCatMotion.Action.Stretch : action == "sit" ? PixelCatMotion.Action.Settle : action == "pet" ? PixelCatMotion.Action.Touch : PixelCatMotion.Action.Greet, now);
        }
        else
        {
            catInteraction = action == "feed" || action == "play" ? action : null; catInteractionStarted = now;
            motion.Preview(action == "stand" ? PixelCatMotion.Action.Stretch : action == "sit" ? PixelCatMotion.Action.Settle : action == "pet" || action == "feed" ? PixelCatMotion.Action.Touch : PixelCatMotion.Action.Greet, now);
        }
        Invalidate();
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        int size = Math.Max(16, Math.Min(Width - 24, Height - 20));
        var bounds = new Rectangle((Width - size) / 2, (Height - size) / 2, size, size);
        if (animator != null) { animator.Configure(PixelCatPreferences.ReducedMotion, false, false, 0, Now); animator.Draw(e.Graphics, bounds, Now); }
        else if (adapter == "dog" && dog != null) dog.DrawLive(e.Graphics, bounds, Now, motion.CurrentAction, PixelCatPreferences.ReducedMotion, false, false, false, motion.ActionSequence);
        else if (cat != null)
        {
            var state = e.Graphics.Save(); float scale = Math.Min(size / 128f, size / 100f);
            e.Graphics.TranslateTransform(bounds.X + (size - 128 * scale) / 2, bounds.Y + (size - 100 * scale) / 2); e.Graphics.ScaleTransform(scale, scale);
            cat.Draw(e.Graphics, new Rectangle(0, 0, 128, 100), motion.Frame, 1);
            PetProps.DrawCat(e.Graphics, catInteraction, Now - catInteractionStarted, PixelCatPreferences.ReducedMotion);
            e.Graphics.Restore(state);
        }
    }
    internal Bitmap Thumbnail(PetDefinition p)
    {
        if (!string.IsNullOrEmpty(p.preview))
        {
            var bitmap = new Bitmap(150, 128);
            using (var source = new Bitmap(PetCatalog.SafePath(p.Root, p.preview)))
            using (var g = Graphics.FromImage(bitmap))
            {
                g.Clear(Color.FromArgb(241, 246, 243));
                float scale = Math.Min(142f / source.Width, 120f / source.Height);
                g.InterpolationMode = p.rendering == "pixel" ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBicubic;
                g.DrawImage(source, new RectangleF((150 - source.Width * scale) / 2, (128 - source.Height * scale) / 2, source.Width * scale, source.Height * scale));
            }
            return bitmap;
        }
        using (var preview = new PetPreview())
        {
            preview.Size = new Size(150, 128); preview.Select(p);
            var bitmap = new Bitmap(150, 128); preview.DrawToBitmap(bitmap, new Rectangle(0, 0, 150, 128)); return bitmap;
        }
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing) { timer.Dispose(); if (animator != null) animator.Dispose(); if (cat != null) cat.Dispose(); if (dog != null) dog.Dispose(); }
        base.Dispose(disposing);
    }
}

internal static class PetProps
{
    internal static void DrawCat(Graphics g, string action, double age, bool reduced)
    {
        if (action == null || age >= 2.5) return;
        double t = reduced ? 0 : age; g.SmoothingMode = SmoothingMode.AntiAlias;
        if (action == "feed")
        {
            float x = 99 - (float)Math.Min(1, t / .7) * 24;
            using (var brush = new SolidBrush(Color.FromArgb(219, 160, 79))) { g.FillEllipse(brush, x, 66, 14, 7); g.FillPolygon(brush, new[] { new PointF(x + 13, 69), new PointF(x + 19, 64), new PointF(x + 19, 74) }); }
        }
        else using (var brush = new SolidBrush(Color.FromArgb(68, 151, 192))) g.FillEllipse(brush, 94 + (float)Math.Sin(t * 5) * 9, 84 - (float)Math.Abs(Math.Sin(t * 5)) * 7, 12, 12);
    }
}

internal sealed class PetSpeechForm : Form
{
    private string message;
    private readonly Timer timer = new Timer { Interval = 15 };
    private readonly System.Diagnostics.Stopwatch clock = new System.Diagnostics.Stopwatch();
    private Point target;
    private bool tailOnBottom = true;
    private int anchorX;
    private float scale = 1;
    private double duration;
    private Rectangle lastPet;
    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= 0x08000000 | 0x00000080; cp.ClassStyle |= 0x00020000; return cp; } }
    internal PetSpeechForm()
    {
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true;
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.Manual; BackColor = BubbleTheme.Surface;
        Font = new Font("Microsoft YaHei UI", 12, FontStyle.Regular, GraphicsUnit.Pixel);
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
        timer.Tick += (_, __) =>
        {
            if (clock.Elapsed.TotalSeconds >= duration) { timer.Stop(); Hide(); return; }
            // A short, one-off arrival; never bounce or loop over the user's work.
            double progress = PixelCatPreferences.ReducedMotion ? 1 : Math.Min(1, clock.Elapsed.TotalSeconds / .16);
            int dy = (int)Math.Round(4 * scale * Math.Pow(1 - progress, 3));
            Location = new Point(target.X, target.Y + (tailOnBottom ? dy : -dy));
        };
        VisibleChanged += (_, __) => { if (!Visible) { timer.Stop(); clock.Stop(); } };
    }
    internal void Say(string text, Rectangle pet)
    {
        message = text ?? "";
        SetVisualScale(Math.Max(1, DeviceDpi / 96f));
        duration = Math.Max(2.2, Math.Min(5, message.Length * .09));
        clock.Restart(); Place(pet); Invalidate(); if (!Visible) Show(); timer.Start();
    }
    internal void SetVisualScale(float value)
    {
        scale = Math.Max(1, Math.Min(3, value));
        if (Math.Abs(Font.Size - 12 * scale) > .01f)
        { Font old = Font; Font = new Font("Microsoft YaHei UI", 12 * scale, FontStyle.Regular, GraphicsUnit.Pixel); old.Dispose(); }
        Size measured = TextRenderer.MeasureText(message ?? "", Font, new Size((int)(220 * scale), 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
        Size = new Size(Math.Max((int)(144 * scale), measured.Width + (int)(58 * scale)), measured.Height + (int)(40 * scale));
    }
    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        SetVisualScale(e.DeviceDpiNew / 96f); Place(lastPet); Invalidate();
    }
    internal void Place(Rectangle pet)
    {
        PlaceWithin(pet, Screen.FromRectangle(pet).WorkingArea);
    }
    internal void PlaceWithin(Rectangle pet, Rectangle area)
    {
        lastPet = pet;
        bool oldSide = tailOnBottom; int oldAnchor = anchorX;
        target = PetBubbleChrome.Place(Size, pet, area, (int)(4 * scale), (int)(8 * scale), out tailOnBottom, out anchorX);
        Location = target;
        if (Region == null || oldSide != tailOnBottom || oldAnchor != anchorX || RegionSize != Size)
        {
            using (var path = PetBubbleChrome.Path(Size, tailOnBottom, anchorX, scale))
            { Region previous = Region; Region = new Region(path); if (previous != null) previous.Dispose(); }
            RegionSize = Size; Invalidate();
        }
    }
    private Size RegionSize;
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e); e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using (var path = PetBubbleChrome.Path(Size, tailOnBottom, anchorX, scale))
        using (var brush = new SolidBrush(BubbleTheme.Surface))
        using (var pen = new Pen(BubbleTheme.Border, 1.5f * scale))
        { e.Graphics.FillPath(brush, path); e.Graphics.DrawPath(pen, path); }
        int top = (int)((tailOnBottom ? 1 : 12) * scale);
        PetBubbleChrome.Paw(e.Graphics, 14 * scale, top + 11 * scale, scale);
        TextRenderer.DrawText(e.Graphics, message, Font, new Rectangle((int)(40 * scale), top + (int)(10 * scale), Width - (int)(54 * scale), Height - (int)(32 * scale)), BubbleTheme.Text, TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
    }
    protected override void Dispose(bool disposing) { if (disposing) { timer.Dispose(); Font.Dispose(); } base.Dispose(disposing); }
}

internal sealed class PetSettingsForm : Form
{
    private readonly ReminderContext app;
    private readonly FlowLayoutPanel cards = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(2) };
    private readonly PetPreview preview = new PetPreview { Dock = DockStyle.Top, Height = 132 };
    private readonly Label detail = new Label { Dock = DockStyle.Top, Height = 66, Padding = new Padding(4), AutoEllipsis = true };
    private readonly TextBox petName = new TextBox { Width = 208, MaxLength = 32 };
    private readonly TrackBar size = new TrackBar { Minimum = 70, Maximum = 150, TickFrequency = 10, Value = 100, Width = 216, Height = 42, SmallChange = 5, LargeChange = 10 };
    private readonly CheckBox edge = new CheckBox { AutoSize = false, Width = 228, Height = 38 };
    private readonly Label sizeLabel = new Label { AutoSize = true };
    private readonly Label status = new Label { AutoSize = true, MaximumSize = new Size(620, 0), ForeColor = Color.FromArgb(173, 65, 44) };
    private PetDefinition selected;
    internal PetSettingsForm(ReminderContext app)
    {
        this.app = app; Text = L10n.T("桌宠设置"); Icon = Program.AppIcon;
        Font = new Font("Microsoft YaHei UI", 9); BackColor = Color.FromArgb(248, 249, 248);
        AutoScaleMode = AutoScaleMode.Dpi; StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(752, 662); MinimumSize = new Size(640, 620);
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(18) };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 70)); root.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); root.RowStyles.Add(new RowStyle(SizeType.Absolute, 54)); root.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
        var header = new Label { Dock = DockStyle.Fill, Text = L10n.T("选一位桌面伙伴") + "\n" + L10n.T("预览和试播不影响计时与统计。"), Font = new Font(Font.FontFamily, 11), Padding = new Padding(2, 5, 0, 0) };
        root.Controls.Add(header, 0, 0);
        var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2 };
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 254)); body.Controls.Add(cards, 0, 0);
        var right = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(10, 0, 0, 0) };
        var options = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        options.Controls.Add(new Label { Text = L10n.T("动作试播"), AutoSize = true });
        var actions = new FlowLayoutPanel { Width = 228, Height = 38, Margin = new Padding(0), WrapContents = false };
        var actionChoice = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 144, AccessibleName = L10n.T("动作试播"), Margin = new Padding(3, 6, 3, 3) };
        string[] actionKeys = { "pet", "feed", "play", "stand", "sit" };
        foreach (var entry in new[] { new[] { "pet", "摸摸" }, new[] { "feed", "给零食" }, new[] { "play", "玩一会儿" }, new[] { "stand", "起身提醒" }, new[] { "sit", "坐下提醒" } })
        {
            actionChoice.Items.Add(L10n.T(entry[1]));
        }
        actionChoice.SelectedIndex = 0; actions.Controls.Add(actionChoice);
        var playPreview = MakeButton("试播"); playPreview.AutoSize = false; playPreview.Width = 70; playPreview.MinimumSize = new Size(64, 30); playPreview.Click += (_, __) => preview.Play(actionKeys[actionChoice.SelectedIndex]); actions.Controls.Add(playPreview);
        options.Controls.Add(actions);
        options.Controls.Add(new Label { Text = L10n.T("名字"), AutoSize = true }); options.Controls.Add(petName);
        size.Value = app.CompanionScale; sizeLabel.Text = L10n.T("显示大小") + "  " + size.Value + "%";
        size.ValueChanged += (_, __) => sizeLabel.Text = L10n.T("显示大小") + "  " + size.Value + "%";
        options.Controls.Add(sizeLabel); options.Controls.Add(size);
        edge.Text = L10n.T("拖到左右边缘时收起"); edge.Checked = app.CompanionEdgeDock; options.Controls.Add(edge);
        // Scrolling keeps all controls accessible on small screens and at larger DPI.
        var detailStack = new Panel { Dock = DockStyle.Top, Height = 430 };
        options.Top = 186; options.Dock = DockStyle.None; detail.Top = 132; detail.Height = 50; detail.Dock = DockStyle.None; detail.Width = 228;
        preview.Dock = DockStyle.None; preview.Width = 228;
        detailStack.Controls.Add(preview); detailStack.Controls.Add(detail); detailStack.Controls.Add(options); right.Controls.Add(detailStack);
        options.SizeChanged += (_, __) => detailStack.Height = Math.Max(430, options.Bottom + 6);
        body.Controls.Add(right, 1, 0); root.Controls.Add(body, 0, 1);
        var import = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
        var zip = MakeButton("导入 ZIP"); zip.Click += (_, __) => { using (var dialog = new OpenFileDialog { Filter = "ZIP (*.zip)|*.zip", Title = L10n.T("导入角色包") }) if (dialog.ShowDialog(this) == DialogResult.OK) Import(dialog.FileName); };
        var folder = MakeButton("导入文件夹"); folder.Click += (_, __) => { using (var dialog = new FolderBrowserDialog { Description = L10n.T("选择包含 character.json 的文件夹") }) if (dialog.ShowDialog(this) == DialogResult.OK) Import(dialog.SelectedPath); };
        import.Controls.Add(zip); import.Controls.Add(folder);
        var recover = MakeButton("找回桌宠"); recover.Click += (_, __) => app.ShowCompanion(); import.Controls.Add(recover); root.Controls.Add(import, 0, 2);
        var footer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2 }; footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 140));
        footer.Controls.Add(status, 0, 0);
        var apply = MakeButton("应用到桌面"); apply.AutoSize = false; apply.Dock = DockStyle.Fill; apply.BackColor = Color.FromArgb(218, 239, 231); apply.Click += (_, __) => {
            if (selected == null) return;
            try { app.SetPetPreferences(selected.id, petName.Text, size.Value, edge.Checked); status.Text = L10n.T("已应用，计时继续。"); BuildCards(selected.id); }
            catch (Exception ex) { status.Text = ex.Message; }
        };
        footer.Controls.Add(apply, 1, 0); root.Controls.Add(footer, 0, 3); Controls.Add(root);
        BuildCards(app.CompanionAppearance);
        Shown += (_, __) => { Rectangle area = Screen.FromControl(this).WorkingArea; if (Height > area.Height - 24) { MinimumSize = new Size(600, 400); Height = area.Height - 24; Top = area.Top + 12; } };
    }
    private static Button MakeButton(string text) { return new Button { Text = L10n.T(text), AutoSize = true, Height = 32, MinimumSize = new Size(74, 30), FlatStyle = FlatStyle.Flat, Margin = new Padding(3), Padding = new Padding(4, 0, 4, 0), Cursor = Cursors.Hand }; }
    private void BuildCards(string selectedId)
    {
        foreach (Control old in cards.Controls.Cast<Control>().ToArray()) { cards.Controls.Remove(old); old.Dispose(); }
        foreach (var p in app.Pets.All)
        {
            var card = new Button { Width = 182, Height = 164, Text = app.PetName(p.id) + (p.id == app.CompanionAppearance ? "  ✓" : ""), TextImageRelation = TextImageRelation.ImageAboveText, FlatStyle = FlatStyle.Flat, BackColor = p.id == selectedId ? Color.FromArgb(222, 240, 232) : Color.White, Margin = new Padding(5), Cursor = Cursors.Hand, AccessibleName = p.DisplayName };
            try { card.Image = preview.Thumbnail(p); } catch (Exception ex) { card.Text += "\n" + ex.Message; card.Enabled = false; }
            card.Disposed += (_, __) => { if (card.Image != null) card.Image.Dispose(); };
            PetDefinition definition = p;
            card.Click += (_, __) => SelectCharacter(definition);
            cards.Controls.Add(card);
        }
        SelectCharacter(app.Pets.Find(selectedId) ?? app.Pets.All[0]);
        if (app.Pets.Errors.Count > 0) status.Text = L10n.T("部分角色未加载：") + string.Join("; ", app.Pets.Errors.ToArray());
    }
    private void SelectCharacter(PetDefinition p)
    {
        try { preview.Select(p); selected = p; petName.Text = app.PetName(p.id); detail.Text = p.Description + (string.IsNullOrWhiteSpace(p.author) ? "" : "\n" + p.author + " · " + p.license); foreach (Button card in cards.Controls) card.BackColor = card.AccessibleName == p.DisplayName ? Color.FromArgb(222, 240, 232) : Color.White; }
        catch (Exception ex) { status.Text = ex.Message; }
    }
    private void Import(string path)
    {
        try { PetDefinition p = app.Pets.Import(path); BuildCards(p.id); status.Text = L10n.T("导入成功，点击应用即可使用。"); }
        catch (Exception ex) { status.Text = L10n.T("导入失败：") + ex.Message; }
    }
}
