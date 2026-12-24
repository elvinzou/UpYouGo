using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Collections.Generic;
using System.Runtime.InteropServices;

internal static class PixelCatPreferences
{
    // https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-systemparametersinfow
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(uint action, uint parameter, [MarshalAs(UnmanagedType.Bool)] out bool value, uint flags);
    internal static bool ReducedMotion
    {
        get { bool enabled; return SystemParametersInfo(0x1042, 0, out enabled, 0) && !enabled; }
    }
}

// Shared by the real desktop companion and the visual review harness.
// Time is supplied by a monotonic clock; there is no render-rate-dependent motion.
internal sealed class PixelCatMotion
{
    internal enum Action { Rest, Blink, Tail, Touch, Stretch, Settle, Look, Greet, Yawn }
    private struct Step
    {
        internal readonly int Frame;
        internal readonly double Duration;
        internal Step(int frame, double duration) { Frame = frame; Duration = duration; }
    }
    private static readonly Step[] Blink = { new Step(1, .07), new Step(2, .10), new Step(3, .07) };
    private static readonly Step[] Tail = { new Step(12, .14), new Step(13, .20), new Step(14, .22), new Step(15, .18), new Step(14, .20), new Step(13, .18), new Step(12, .16) };
    private static readonly Step[] LegacyTouch = { new Step(4, .12), new Step(5, .20), new Step(6, .26), new Step(5, .14), new Step(7, .16) };
    private static readonly Step[] LegacyStretch = { new Step(8, .20), new Step(9, .20), new Step(10, .22), new Step(11, .65), new Step(10, .20), new Step(9, .18), new Step(8, .14) };
    private static readonly Step[] Settle = { new Step(4, .18), new Step(5, .36), new Step(2, .32), new Step(3, .16) };
    private static readonly Step[] DogSettle = { new Step(11, .22), new Step(10, .22), new Step(9, .22), new Step(8, .22), new Step(0, .45) };
    private static readonly Step[] Touch = { new Step(20, .13), new Step(21, .18), new Step(22, .18), new Step(21, .19), new Step(22, .19), new Step(23, .58), new Step(6, .18), new Step(20, .20), new Step(7, .14) };
    private static readonly Step[] Stretch = { new Step(8, .18), new Step(9, .18), new Step(24, .22), new Step(25, .24), new Step(26, .85), new Step(25, .22), new Step(24, .20), new Step(9, .18), new Step(8, .16) };
    private static readonly Step[] Yawn = { new Step(8, .16), new Step(9, .16), new Step(24, .22), new Step(25, .24), new Step(27, .65), new Step(26, .30), new Step(25, .18), new Step(24, .16), new Step(9, .16), new Step(8, .18) };
    private static readonly Step[] LookLeft = { new Step(16, .10), new Step(17, .16), new Step(18, .60), new Step(17, .18), new Step(16, .14) };
    private static readonly Step[] LookRight = { new Step(16, .10), new Step(17, .16), new Step(19, .60), new Step(17, .18), new Step(16, .14) };
    private static readonly Step[] Greet = { new Step(16, .12), new Step(17, .18), new Step(28, .22), new Step(29, .42), new Step(30, .24), new Step(28, .16), new Step(17, .14), new Step(16, .16) };
    private bool extraAffection, lookRight;
    private double nextLookAt, nextBigActionAt = 25;
    internal bool Expressive { get; set; }
    internal bool Canine { get; set; }
    private readonly Random random;
    private Step[] clip;
    private int step;
    private double endsAt;
    private double nextAt = 3;
    private bool dragging, attention, reducedMotion, lowActivity;
    private int reminder; // 0 = none, 1 = stand/stretch, 2 = sit/settle
    // Each shuffled round contains all three gestures, so visible idle motion
    // cannot be starved by a long run of randomly selected blinks.
    private readonly Action[] idleRound = { Action.Look, Action.Tail, Action.Blink };
    private int idleIndex = 3;
    private Action lastIdle = Action.Rest;
    internal int Frame { get; private set; }
    internal Action CurrentAction { get; private set; }
    internal int ActionSequence { get; private set; }

    internal PixelCatMotion(int seed) { random = new Random(seed); Expressive = true; }

    internal void Configure(bool reduced, bool quiet, double now)
    {
        if (reducedMotion != reduced || lowActivity != quiet)
        {
            reducedMotion = reduced;
            lowActivity = quiet;
            Rest(now);
        }
    }

    internal void SetReminder(int value, double now)
    {
        if (reminder == value) return;
        reminder = value;
        Rest(now);
        if (value != 0 && !dragging && !reducedMotion)
            Play(value == 1 ? Action.Stretch : Action.Settle, now);
    }

    internal void SetAttention(bool value) { attention = value; if (clip == null) Frame = RestFrame; }

    internal bool LookToward(double horizontal, double now)
    {
        attention = true;
        lookRight = horizontal >= 0;
        if (!Expressive || reducedMotion || dragging || reminder != 0 || clip != null || now < nextLookAt) return false;
        nextLookAt = now + 2.5;
        Play(Action.Look, now);
        return true;
    }

    internal void SetDragging(bool value, double now)
    {
        dragging = value;
        Rest(now);
        if (!value && reminder != 0) nextAt = now + .8;
    }

    internal bool TouchAt(double now)
    {
        if (dragging || reminder != 0) return false;
        // Restarting a touch mid-gesture would snap the head back; let it finish.
        if (CurrentAction == Action.Touch) { if (!reducedMotion) extraAffection = true; return true; }
        if (reducedMotion) { Frame = 5; endsAt = now + .65; clip = null; CurrentAction = Action.Touch; return true; }
        Play(Action.Touch, now);
        return true;
    }

    internal void Preview(Action action, double now)
    {
        reminder = 0;
        dragging = false;
        if (action == Action.Rest || reducedMotion) Rest(now);
        else Play(action, now);
    }

    private int RestFrame { get { return !dragging && attention && reminder == 0 ? (Canine ? 12 : Expressive ? 16 : 8) : 0; } }
    private void Rest(double now)
    {
        clip = null;
        extraAffection = false;
        step = 0;
        CurrentAction = Action.Rest;
        Frame = RestFrame;
        nextAt = now + (reminder != 0 ? 10 + random.NextDouble() * 5 : lowActivity ? 8 + random.NextDouble() * 7 : 2.5 + random.NextDouble() * 4.5);
    }

    private void Play(Action action, double now)
    {
        if (!Expressive && (action == Action.Look || action == Action.Greet)) action = Action.Blink;
        if (!Expressive && action == Action.Yawn) action = Action.Stretch;
        switch (action)
        {
            case Action.Blink: clip = Blink; break;
            case Action.Tail: clip = Tail; break;
            case Action.Touch: clip = Expressive ? Touch : LegacyTouch; break;
            case Action.Stretch: clip = Expressive ? Stretch : LegacyStretch; break;
            case Action.Yawn: clip = Yawn; break;
            case Action.Look: clip = lookRight ? LookRight : LookLeft; break;
            case Action.Greet: clip = Greet; break;
            default: clip = Canine ? DogSettle : Settle; break;
        }
        CurrentAction = action;
        ActionSequence++;
        step = 0;
        Frame = clip[0].Frame;
        endsAt = now + clip[0].Duration;
    }

    private Action NextIdle()
    {
        if (idleIndex == idleRound.Length)
        {
            for (int i = idleRound.Length - 1; i > 0; i--)
            {
                int j = random.Next(i + 1);
                Action swap = idleRound[i]; idleRound[i] = idleRound[j]; idleRound[j] = swap;
            }
            // Start with a clearly visible gesture; avoid a repeat across rounds.
            if (idleRound[0] == lastIdle || (lastIdle == Action.Rest && idleRound[0] == Action.Blink))
            {
                Action swap = idleRound[0]; idleRound[0] = idleRound[1]; idleRound[1] = swap;
            }
            idleIndex = 0;
        }
        return idleRound[idleIndex++];
    }

    internal bool Advance(double now)
    {
        int before = Frame;
        if (dragging) return false;
        if (reducedMotion)
        {
            if (CurrentAction == Action.Touch && now >= endsAt) Rest(now);
            return before != Frame;
        }
        while (clip != null && now >= endsAt)
        {
            if (++step >= clip.Length)
            {
                if (CurrentAction == Action.Touch && extraAffection)
                {
                    extraAffection = false;
                    Play(Action.Touch, now);
                }
                else Rest(now);
                break;
            }
            Frame = clip[step].Frame;
            endsAt += clip[step].Duration;
        }
        if (clip == null && now >= nextAt)
        {
            if (reminder != 0) Play(reminder == 1 ? Action.Stretch : Action.Settle, now);
            else
            {
                Action action = NextIdle();
                // Occasional big gestures replace only a blink, preserving the
                // guaranteed head and tail gestures even without pointer input.
                if (Expressive && !lowActivity && now >= nextBigActionAt && action == Action.Blink)
                {
                    action = random.Next(2) == 0 ? Action.Yawn : Action.Greet;
                    nextBigActionAt = now + 40 + random.NextDouble() * 30;
                }
                lookRight = random.Next(2) == 0;
                lastIdle = action;
                Play(action, now);
            }
        }
        return before != Frame;
    }
}

// Posture timing is shared by the real reminder and the independent preview.
// A sit demo first establishes a standing pose, so clicking it while seated
// still demonstrates the descent. Reminders hold their endpoint until cleared.
internal sealed class DogPostureMotion
{
    private int kind;
    private double since, from;
    internal int Reminder { get; private set; }
    internal double Standing { get; private set; }
    internal bool Active { get { return kind != 0 || Standing > .0001; } }
    internal bool GestureActive { get { return kind > 0; } }
    internal void Reset() { kind = Reminder = 0; since = from = Standing = 0; }
    internal void Begin(int value, double now)
    {
        if (value == kind) return;
        kind = value; since = now; from = Standing;
    }
    internal void Cancel(double now) { if (kind == -1 || (kind == 0 && Standing == 0)) return; kind = -1; since = now; from = Standing; }
    internal void Freeze(double elapsed) { since += elapsed; }
    private static double Ease(double time)
    {
        if (time <= 0) return 0; if (time >= 1) return 1;
        // cubic-bezier(.77, 0, .175, 1), the on-screen motion token.
        double low = 0, high = 1;
        for (int i = 0; i < 16; i++) { double t = (low + high) * .5, u = 1 - t; double x = 3 * u * u * t * .77 + 3 * u * t * t * .175 + t * t * t; if (x < time) low = t; else high = t; }
        double solved = (low + high) * .5; return solved * solved * (3 - 2 * solved);
    }
    internal void Update(double now, bool reduced, int reminder, int requested)
    {
        if (reminder != Reminder)
        {
            Reminder = reminder;
            if (reminder != 0) Begin(reminder, now); else Cancel(now);
        }
        else if (reminder == 0 && requested != 0) Begin(requested, now);
        double age = Math.Max(0, now - since);
        if (kind == 1)
        {
            if (Reminder == 1) Standing = reduced ? 1 : from + (1 - from) * Ease(age / .65);
            else if (age < 1.1) Standing = reduced ? 1 : from + (1 - from) * Ease(age / .65);
            else { Standing = reduced ? 0 : 1 - Ease((age - 1.1) / .60); if (age >= 1.7) kind = 0; }
        }
        else if (kind == 2)
        {
            double prepare = from < .98 ? .35 : 0;
            if (reduced) Standing = 0;
            else if (age < prepare) Standing = from + (1 - from) * Ease(age / prepare);
            else Standing = 1 - Ease((age - prepare - .15) / .65);
            if (age >= prepare + .80 && Reminder != 2) { kind = 0; Standing = 0; }
        }
        else if (kind == -1)
        {
            Standing = reduced ? 0 : from * (1 - Ease(age / .25));
            if (age >= .25 || reduced) { kind = 0; Standing = 0; }
        }
    }
}

// Continuous facial motion preserves the original seated face. The lower body
// can morph to the existing standing artwork without hard-cutting whole poses.
internal enum DogInteraction { None, Greeting, Pet, Treat, Play }

internal sealed class DogLivePose
{
    private readonly DogPostureMotion posture = new DogPostureMotion();
    private double lastTime = double.NaN, actionSince, blinkSince = -100, touchLid;
    private int previousSequence;
    private double interactionSince, interactionUntil, nextGreeting, pointerX, pointerY, proximity;
    private bool pointerWasNear;
    private DogInteraction interaction;
    private PixelCatMotion.Action previousAction = PixelCatMotion.Action.Rest;
    internal double HeadAngle { get; private set; }
    internal double Breath { get; private set; }
    internal double HeadLift { get; private set; }
    internal double Blink { get; private set; }
    internal double Joy { get; private set; }
    internal double MouthOpen { get; private set; }
    internal double BodySway { get; private set; }
    internal double Bounce { get; private set; }
    internal double PawLift { get; private set; }
    internal double EarPerk { get; private set; }
    internal double GazeX { get; private set; }
    internal double GazeY { get; private set; }
    internal double Nuzzle { get; private set; }
    internal DogInteraction Interaction { get { return interaction; } }
    internal double InteractionAge { get; private set; }
    internal double Standing { get { return posture.Standing; } }
    internal void BeginPosture(int value, double now) { posture.Begin(value, now); interaction = DogInteraction.None; interactionUntil = now; }
    internal void CancelPosture(double now) { posture.Cancel(now); }

    internal void Reset()
    {
        posture.Reset();
        lastTime = double.NaN; HeadAngle = Breath = HeadLift = Blink = touchLid = 0;
        Joy = MouthOpen = BodySway = Bounce = PawLift = EarPerk = GazeX = GazeY = Nuzzle = 0;
        interactionSince = interactionUntil = nextGreeting = pointerX = pointerY = proximity = 0;
        interaction = DogInteraction.None; pointerWasNear = false;
        blinkSince = -100; previousAction = PixelCatMotion.Action.Rest; previousSequence = 0;
    }

    internal void PointAt(double x, double y, double near)
    {
        pointerX = Math.Max(-1, Math.Min(1, x)); pointerY = Math.Max(-1, Math.Min(1, y));
        proximity = Math.Max(0, Math.Min(1, near));
    }

    internal void Interact(DogInteraction value, double now)
    {
        if (interaction != value || now >= interactionUntil) interactionSince = now;
        interaction = value;
        interactionUntil = Math.Max(interactionUntil, now + (value == DogInteraction.Play ? 2.5 : value == DogInteraction.Treat ? 2.1 : value == DogInteraction.Greeting ? 1.1 : 1.8));
        nextGreeting = now + 5;
    }

    private static double Smooth(double value) { value = Math.Max(0, Math.Min(1, value)); return value * value * (3 - 2 * value); }
    internal void Update(double now, PixelCatMotion.Action action, bool reduced, bool dragging, bool quiet, bool reminding, int sequence = 0, int reminderPosture = 0)
    {
        double elapsed = double.IsNaN(lastTime) ? 0 : Math.Max(0, now - lastTime);
        double dt = Math.Min(.1, elapsed);
        lastTime = now;
        if (dragging) { posture.Freeze(elapsed); return; }
        bool actionChanged = action != previousAction || sequence != previousSequence;
        int requested = action == PixelCatMotion.Action.Stretch ? 1 : action == PixelCatMotion.Action.Settle ? 2 : 0;
        int duePosture = !reminding ? 0 : reminderPosture != 0 ? reminderPosture : requested != 0 ? requested : posture.Reminder;
        posture.Update(now, reduced, duePosture, actionChanged ? requested : 0);
        if (actionChanged)
        {
            actionSince = now;
            if (action == PixelCatMotion.Action.Blink) blinkSince = now;
            if (action == PixelCatMotion.Action.Touch && !reminding) Interact(DogInteraction.Pet, now);
            previousAction = action;
            previousSequence = sequence;
        }
        bool near = proximity > .55;
        if (near && !pointerWasNear && now >= nextGreeting && !quiet && !reminding && !posture.GestureActive) Interact(DogInteraction.Greeting, now);
        pointerWasNear = near;
        if (reminding || posture.GestureActive) { interaction = DogInteraction.None; interactionUntil = now; }
        InteractionAge = Math.Max(0, now - interactionSince);
        bool active = interaction != DogInteraction.None && now < interactionUntil;
        double joyTarget = active ? (interaction == DogInteraction.Greeting ? .7 : 1) : 0;
        double social = active ? 1 - Smooth((now - interactionUntil + .35) / .35) : 0;
        if (reduced)
        {
            HeadAngle = Breath = HeadLift = 0;
            BodySway = Bounce = PawLift = EarPerk = GazeX = GazeY = Nuzzle = 0;
            Joy = joyTarget; MouthOpen = active ? 1 : 0; Blink = 0;
            touchLid = 0;
            return;
        }
        double age = now - actionSince;
        double targetAngle = Math.Sin(now * 1.8) * (quiet ? .25 : .6) + pointerX * proximity * 1.5;
        double affection = 0;
        if (action == PixelCatMotion.Action.Touch)
        {
            // The old 1.2-second attack exceeded the entire .88-second touch
            // clip. Reach a visible pose promptly, then settle within the clip.
            if (age < .14) affection = Math.Sin(age / .14 * Math.PI / 2);
            else if (age < .38) affection = 1;
            else if (age < .70) { double t = (age - .38) / .32; affection = 1 - t * t * (3 - 2 * t); }
            targetAngle += 11 * affection;
        }
        else if (action == PixelCatMotion.Action.Tail)
            targetAngle += (quiet ? 1 : 3) * Math.Sin(Math.Min(1, age / .72) * Math.PI);
        double smoothing = 1 - Math.Exp(-dt * 20);
        HeadAngle += (targetAngle - HeadAngle) * smoothing;
        Joy += (joyTarget - Joy) * (1 - Math.Exp(-dt * 14));
        double approach = active ? Smooth(InteractionAge / .16) * social : 0;
        double petting = interaction == DogInteraction.Pet ? approach : 0;
        double playful = interaction == DogInteraction.Play ? approach : 0;
        double greeting = interaction == DogInteraction.Greeting ? approach : 0;
        double eating = interaction == DogInteraction.Treat ? approach : 0;
        double eatMouth = InteractionAge < .45 ? .3 : .70 + .30 * Math.Sin((InteractionAge - .45) * Math.PI * 9);
        double mouthTarget = active ? (eating > 0 ? Math.Max(.25, eatMouth) : 1) : 0;
        MouthOpen += (mouthTarget - MouthOpen) * (1 - Math.Exp(-dt * 18));
        EarPerk += ((Math.Max(proximity * .65, approach)) - EarPerk) * (1 - Math.Exp(-dt * 16));
        double gazeTargetX = active && interaction == DogInteraction.Treat ? .3 * Math.Max(0, 1 - InteractionAge / .6)
            : active && interaction == DogInteraction.Play ? -.62 + .26 * Math.Sin(InteractionAge * Math.PI * 1.6) : pointerX * proximity;
        double gazeTargetY = active && interaction == DogInteraction.Play ? .6 : pointerY * proximity * .65;
        GazeX += (gazeTargetX - GazeX) * (1 - Math.Exp(-dt * 18));
        GazeY += (gazeTargetY - GazeY) * (1 - Math.Exp(-dt * 18));
        // The shoulders respond after the face, with a smaller, faster rump
        // wiggle. Feet stay grounded except for one explicit invitation paw.
        double shoulder = Math.Sin(Math.Max(0, InteractionAge - .10) * Math.PI * 5.5);
        BodySway = (.009 * petting + .015 * playful + .005 * greeting) * shoulder;
        Nuzzle += ((.025 * petting + .018 * greeting + .012 * eating) - Nuzzle) * (1 - Math.Exp(-dt * 14));
        double pawWave = Math.Max(0, Math.Sin(Math.Max(0, InteractionAge - .24) * Math.PI * (playful > 0 ? 3 : 2)));
        PawLift += ((Math.Min(1, petting * .65 + playful + greeting * .4) * pawWave) - PawLift) * (1 - Math.Exp(-dt * 18));
        Bounce = playful * .023 * Math.Max(0, Math.Sin(Math.Max(0, InteractionAge - .16) * Math.PI * 5));
        HeadLift += ((reminding ? .014 : affection * -.012 + eating * .006) - HeadLift) * smoothing;
        Breath = .004 * Math.Sin(now * Math.PI * 2 / 3.2) * (quiet ? .45 : 1);
        double blinkAge = now - blinkSince;
        // One smooth close/open cycle. Only eye pixels change; the face and
        // body always come from the same base artwork.
        // Happy eyes stay bright and open, with only a brief soft squint.
        touchLid += (affection * .25 - touchLid) * (1 - Math.Exp(-dt * 22));
        Blink = Math.Max(touchLid, blinkAge >= 0 && blinkAge < .18 ? Math.Pow(Math.Sin(Math.PI * blinkAge / .18), 2) : 0);
    }
}

// Photo-referenced dog artwork: use its complete alpha, natural proportions and
// smooth sampling. Cat-specific silhouette filtering would discard fine fur.
internal sealed class ReferenceDogSprites : IDisposable
{
    private readonly Bitmap image;
    private readonly Rectangle[] frames = new Rectangle[16];
    private readonly Region[] silhouettes = new Region[16];
    private int maxWidth, maxHeight;
    private const int LiveSourceSize = 256;
    private byte[] liveOpen, liveClosed, liveHappy, livePixels;
    private byte[] liveStanding;
    private double[] seatedLeft, seatedRight, standingLeft, standingRight;
    // Everything above the neck translates together; never squeeze the face.
    private static readonly double[] SeatedRows = { 0, .66, .80, .94, 1 };
    private static readonly double[] StandingRows = { .065, .725, .78, .94, 1 };
    private Bitmap liveBitmap;
    private readonly DogLivePose livePose = new DogLivePose();
    internal ReferenceDogSprites(string path)
    {
        using (var source = new Bitmap(path)) image = new Bitmap(source);
        try { ReadFrames(); }
        catch
        {
            foreach (var region in silhouettes) if (region != null) region.Dispose();
            image.Dispose();
            throw;
        }
    }

    private void ReadFrames()
    {
        // Generated artwork has a visual 4x4 layout, not guaranteed integral
        // cell boundaries. Find each complete dog so no ears/paws are sliced.
        int width = image.Width, height = image.Height, count = width * height;
        var alpha = new bool[count];
        var visited = new bool[count];
        var queue = new int[count];
        for (int y = 0; y < height; y++) for (int x = 0; x < width; x++)
            alpha[y * width + x] = image.GetPixel(x, y).A >= 64;
        int found = 0;
        for (int start = 0; start < count; start++)
        {
            if (visited[start] || !alpha[start]) continue;
            int read = 0, write = 1, left = width, top = height, right = 0, bottom = 0;
            queue[0] = start; visited[start] = true;
            while (read < write)
            {
                int p = queue[read++], x = p % width, y = p / width;
                left = Math.Min(left, x); right = Math.Max(right, x);
                top = Math.Min(top, y); bottom = Math.Max(bottom, y);
                for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = x + dx, ny = y + dy;
                    if (nx < 0 || ny < 0 || nx >= width || ny >= height) continue;
                    int n = ny * width + nx;
                    if (!visited[n] && alpha[n]) { visited[n] = true; queue[write++] = n; }
                }
            }
            if (write < Math.Max(256, count / 1000)) continue;
            int column = Math.Min(3, (left + right) * 2 / width);
            int row = Math.Min(3, (top + bottom) * 2 / height);
            int frame = row * 4 + column;
            if (silhouettes[frame] != null) throw new InvalidDataException("Dog atlas has multiple subjects in one cell.");
            var bounds = Rectangle.Intersect(Rectangle.FromLTRB(left - 2, top - 2, right + 3, bottom + 3), new Rectangle(0, 0, width, height));
            var mask = new bool[bounds.Width * bounds.Height];
            for (int i = 0; i < write; i++)
            {
                int x = queue[i] % width - bounds.Left, y = queue[i] / width - bounds.Top;
                mask[y * bounds.Width + x] = true;
            }
            using (var outline = new GraphicsPath(FillMode.Winding))
            {
                for (int y = 0; y < bounds.Height; y++)
                {
                    int x = 0;
                    while (x < bounds.Width)
                    {
                        while (x < bounds.Width && !mask[y * bounds.Width + x]) x++;
                        int first = x;
                        while (x < bounds.Width && mask[y * bounds.Width + x]) x++;
                        // Keep soft fur along the alpha boundary, while excluding
                        // nearby sprites whose rectangular bounds can overlap.
                        if (x > first) outline.AddRectangle(new Rectangle(bounds.Left + first - 1, bounds.Top + y - 1, x - first + 2, 3));
                    }
                }
                silhouettes[frame] = new Region(outline);
            }
            frames[frame] = bounds;
            maxWidth = Math.Max(maxWidth, bounds.Width);
            maxHeight = Math.Max(maxHeight, bounds.Height);
            found++;
        }
        if (found != 16) throw new InvalidDataException("Dog atlas must contain sixteen complete separated poses.");
    }

    internal static ReferenceDogSprites TryLoad(string root)
    {
        string path = Path.Combine(root, "Assets", "dog_reference", "dog-atlas.png");
        if (!File.Exists(path)) return null;
        try { return new ReferenceDogSprites(path); }
        catch (ArgumentException) { return null; }
        catch (IOException) { return null; }
        catch (ExternalException) { return null; }
    }

    internal void Draw(Graphics g, Rectangle bounds, int frame)
    {
        frame = Math.Max(0, Math.Min(15, frame));
        Rectangle source = frames[frame];
        // One scale for all poses; only normalize the ground contact and center.
        float ratio = Math.Min((bounds.Width - 12f) / maxWidth, (bounds.Height - 12f) / maxHeight);
        int width = Math.Max(1, (int)Math.Round(source.Width * ratio));
        int height = Math.Max(1, (int)Math.Round(source.Height * ratio));
        var destination = new Rectangle(bounds.Left + (bounds.Width - width) / 2, bounds.Bottom - height - 6, width, height);
        var state = g.Save();
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        using (var clip = silhouettes[frame].Clone())
        using (var transform = new Matrix(width / (float)source.Width, 0, 0, height / (float)source.Height,
            destination.Left - source.Left * width / (float)source.Width, destination.Top - source.Top * height / (float)source.Height))
        {
            clip.Transform(transform);
            g.SetClip(clip, CombineMode.Intersect);
            g.DrawImage(image, destination, source, GraphicsUnit.Pixel);
        }
        g.Restore(state);
    }

    internal void ResetLive() { livePose.Reset(); }
    internal void BeginPosture(int value, double now) { livePose.BeginPosture(value, now); }
    internal void CancelPosture(double now) { livePose.CancelPosture(now); }
    internal void PointAt(double x, double y, double near) { livePose.PointAt(x, y, near); }
    internal void Interact(DogInteraction value, double now) { livePose.Interact(value, now); }

    private byte[] ReadLiveSource(int frame)
    {
        using (var bitmap = new Bitmap(LiveSourceSize, LiveSourceSize, PixelFormat.Format32bppPArgb))
        {
            using (var graphics = Graphics.FromImage(bitmap))
            {
                if (frame == 10)
                {
                    // Align the existing happy pose to the seated face using
                    // its eye landmarks. Only its mouth will be composited;
                    // the reference dog's nose, eyes, ears and body stay intact.
                    graphics.TranslateTransform(8.6f, -14.5f);
                    graphics.RotateTransform(2.36f);
                    graphics.ScaleTransform(1.061f, 1.061f);
                }
                Draw(graphics, new Rectangle(0, 0, LiveSourceSize, LiveSourceSize), frame);
            }
            var data = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
            try
            {
                var result = new byte[LiveSourceSize * LiveSourceSize * 4];
                Marshal.Copy(data.Scan0, result, 0, result.Length);
                return result;
            }
            finally { bitmap.UnlockBits(data); }
        }
    }

    private static void ReadSilhouetteSpans(byte[] pixels, out double[] left, out double[] right)
    {
        left = new double[LiveSourceSize]; right = new double[LiveSourceSize];
        for (int y = 0; y < LiveSourceSize; y++)
        {
            int first = LiveSourceSize, last = -1;
            for (int x = 0; x < LiveSourceSize; x++) if (pixels[(y * LiveSourceSize + x) * 4 + 3] >= 64) { first = Math.Min(first, x); last = x; }
            left[y] = first < LiveSourceSize ? Math.Max(0, first - 2) : 0;
            right[y] = last >= 0 ? Math.Min(LiveSourceSize - 1, last + 2) : -1;
        }
    }

    private static double PostureRow(double position, double amount, bool standing)
    {
        double first = StandingRows[0] * amount;
        if (position < first) return position - first;
        for (int i = 1; i < SeatedRows.Length; i++)
        {
            double previous = SeatedRows[i - 1] + (StandingRows[i - 1] - SeatedRows[i - 1]) * amount;
            double next = SeatedRows[i] + (StandingRows[i] - SeatedRows[i]) * amount;
            if (position <= next)
            {
                double t = (position - previous) / (next - previous);
                return standing ? StandingRows[i - 1] + (StandingRows[i] - StandingRows[i - 1]) * t : SeatedRows[i - 1] + (SeatedRows[i] - SeatedRows[i - 1]) * t;
            }
        }
        return position;
    }

    private bool MapPosture(ref double x, ref double y, double amount, out double standX, out double standY, out double blend)
    {
        double seatY = PostureRow(y / LiveSourceSize, amount, false), targetY = PostureRow(y / LiveSourceSize, amount, true);
        double body = Math.Max(0, Math.Min(1, (seatY - .66) / .08));
        blend = amount * body * body * (3 - 2 * body);
        standX = x; standY = targetY * LiveSourceSize;
        if (seatY < 0 || seatY >= 1 || targetY < 0 || targetY >= 1) return false;
        int seatRow = Math.Min(LiveSourceSize - 1, (int)(seatY * LiveSourceSize));
        int targetRow = Math.Min(LiveSourceSize - 1, (int)(targetY * LiveSourceSize));
        double sl = seatedLeft[seatRow], sr = seatedRight[seatRow], tl = standingLeft[targetRow], tr = standingRight[targetRow];
        if (sr < sl && tr < tl) return false;
        if (sr < sl) { sl = tl; sr = tr; }
        if (tr < tl) { tl = sl; tr = sr; }
        double currentLeft = sl + (tl - sl) * blend, currentRight = sr + (tr - sr) * blend;
        double horizontal = (x - currentLeft) / Math.Max(1, currentRight - currentLeft);
        x = sl + horizontal * (sr - sl); y = seatY * LiveSourceSize;
        standX = tl + horizontal * (tr - tl);
        return true;
    }

    private static double Sample(byte[] pixels, double x, double y, int channel)
    {
        if (x < 0 || y < 0 || x >= LiveSourceSize - 1 || y >= LiveSourceSize - 1) return 0;
        int ix = (int)x, iy = (int)y, top = (iy * LiveSourceSize + ix) * 4 + channel, bottom = top + LiveSourceSize * 4;
        double fx = x - ix, fy = y - iy;
        return (pixels[top] * (1 - fx) + pixels[top + 4] * fx) * (1 - fy) + (pixels[bottom] * (1 - fx) + pixels[bottom + 4] * fx) * fy;
    }

    internal void DrawLive(Graphics graphics, Rectangle bounds, double now, PixelCatMotion.Action action, bool reduced, bool dragging, bool quiet, bool reminding, int sequence = 0, int reminderPosture = 0)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0) return;
        if (liveOpen == null) { liveOpen = ReadLiveSource(0); liveClosed = ReadLiveSource(2); liveHappy = ReadLiveSource(10); }
        if (liveBitmap == null || liveBitmap.Width != bounds.Width || liveBitmap.Height != bounds.Height)
        {
            if (liveBitmap != null) liveBitmap.Dispose();
            liveBitmap = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppPArgb);
            livePixels = new byte[bounds.Width * bounds.Height * 4];
        }
        livePose.Update(now, action, reduced, dragging, quiet, reminding, sequence, reminderPosture);
        double posture = livePose.Standing;
        if (posture > .0001 && liveStanding == null)
        {
            liveStanding = ReadLiveSource(11);
            ReadSilhouetteSpans(liveOpen, out seatedLeft, out seatedRight);
            ReadSilhouetteSpans(liveStanding, out standingLeft, out standingRight);
        }
        int width = bounds.Width, height = bounds.Height;
        // Native borderless WinForms windows may be widened to the Windows
        // minimum (136 on this machine). Never stretch a square source across
        // that client rectangle: letterbox a single uniform-scale viewport.
        double viewport = Math.Min(width, height);
        double viewportLeft = (width - viewport) / 2, viewportTop = (height - viewport) / 2;
        double pivot = LiveSourceSize * (.53 + .065 * posture);
        for (int y = 0; y < height; y++)
        {
            double v = (y - viewportTop + .5) / viewport;
            double headWeight = Math.Max(0, Math.Min(1, (.70 + .065 * posture - v) / .30));
            headWeight = headWeight * headWeight * (3 - 2 * headWeight);
            double angle = -livePose.HeadAngle * Math.PI / 180 * headWeight;
            double cosine = Math.Cos(angle), sine = Math.Sin(angle);
            double sourceY = LiveSourceSize * (.95 + (v - .95) / (1 + livePose.Breath));
            sourceY += livePose.HeadLift * LiveSourceSize * headWeight;
            double bodyWeight = Math.Max(0, Math.Min(1, (.94 - v) / .38));
            sourceY += livePose.Bounce * LiveSourceSize * bodyWeight;
            double dy = sourceY - pivot;
            for (int x = 0; x < width; x++)
            {
                double dx = (x - viewportLeft + .5) / viewport * LiveSourceSize - LiveSourceSize * .5;
                dx -= livePose.BodySway * LiveSourceSize * bodyWeight;
                double headScale = 1 + livePose.Nuzzle * headWeight;
                double sx = LiveSourceSize * .5 + (dx * cosine - dy * sine) / headScale;
                double sy = pivot + (dx * sine + dy * cosine) / headScale;
                double standX = 0, standY = 0, postureBlend = 0;
                if (posture > .0001 && !MapPosture(ref sx, ref sy, posture, out standX, out standY, out postureBlend))
                {
                    int clear = (y * width + x) * 4;
                    livePixels[clear] = livePixels[clear + 1] = livePixels[clear + 2] = livePixels[clear + 3] = 0;
                    continue;
                }
                double nx = sx / LiveSourceSize, ny = sy / LiveSourceSize;
                if (ny < .30 && livePose.EarPerk > .001)
                {
                    double earCenter = nx < .5 ? .32 : .66;
                    double earWeight = Math.Max(0, Math.Min(1, (.30 - ny) / .12)) * Math.Max(0, Math.Min(1, (.15 - Math.Abs(nx - earCenter)) / .07));
                    double earAngle = (nx < .5 ? -1 : 1) * .07 * livePose.EarPerk * earWeight;
                    double ex = nx - earCenter, ey = ny - .28;
                    sx = (earCenter + ex * Math.Cos(earAngle) - ey * Math.Sin(earAngle)) * LiveSourceSize;
                    sy = (.28 + ex * Math.Sin(earAngle) + ey * Math.Cos(earAngle) + .004 * livePose.EarPerk * earWeight) * LiveSourceSize;
                }
                if (ny > .70 && nx > .22 && nx < .47 && livePose.PawLift > .001)
                {
                    double pawWeight = Math.Max(0, Math.Min(1, (ny - .71) / .14)) * Math.Max(0, Math.Min(1, (.125 - Math.Abs(nx - .345)) / .045));
                    double pawAngle = -.32 * livePose.PawLift * pawWeight;
                    double px = nx - .345, py = ny - .735;
                    sx = (.345 + px * Math.Cos(pawAngle) - py * Math.Sin(pawAngle)) * LiveSourceSize;
                    sy = (.735 + px * Math.Sin(pawAngle) + py * Math.Cos(pawAngle)) * LiveSourceSize;
                }
                int offset = (y * width + x) * 4;
                if (sx < 0 || sy < 0 || sx >= LiveSourceSize - 1 || sy >= LiveSourceSize - 1)
                {
                    livePixels[offset] = livePixels[offset + 1] = livePixels[offset + 2] = livePixels[offset + 3] = 0;
                    continue;
                }
                // Feather the original closed-eye texture over each eye only.
                double eyeX = sx / LiveSourceSize, eyeY = sy / LiveSourceSize;
                double leftEyeX = (eyeX - .357) / .052, rightEyeX = (eyeX - .636) / .052;
                double leftY = (eyeY - .333) / .032, rightY = (eyeY - .337) / .032;
                double leftEye = leftEyeX * leftEyeX + leftY * leftY;
                double rightEye = rightEyeX * rightEyeX + rightY * rightY;
                double eyeMask = Math.Max(0, Math.Min(1, (1 - Math.Min(leftEye, rightEye)) * 4));
                double eyeBlend = livePose.Blink * eyeMask;
                sx -= livePose.GazeX * .009 * LiveSourceSize * eyeMask;
                sy -= livePose.GazeY * .006 * LiveSourceSize * eyeMask;
                sx = Math.Max(0, Math.Min(LiveSourceSize - 2, sx)); sy = Math.Max(0, Math.Min(LiveSourceSize - 2, sy));
                double mouthX = (nx - .495) / .19, mouthY = (ny - .535) / .128;
                double mouthMask = Math.Max(0, Math.Min(1, (1 - mouthX * mouthX - mouthY * mouthY) * 4));
                mouthMask *= Math.Max(0, Math.Min(1, (ny - .445) / .04));
                double smile = livePose.MouthOpen * mouthMask;
                int ix = (int)sx, iy = (int)sy;
                double fx = sx - ix, fy = sy - iy;
                int top = (iy * LiveSourceSize + ix) * 4;
                int bottom = top + LiveSourceSize * 4;
                for (int channel = 0; channel < 4; channel++)
                {
                    double open = (liveOpen[top + channel] * (1 - fx) + liveOpen[top + 4 + channel] * fx) * (1 - fy)
                        + (liveOpen[bottom + channel] * (1 - fx) + liveOpen[bottom + 4 + channel] * fx) * fy;
                    if (eyeBlend > 0)
                    {
                        double closed = (liveClosed[top + channel] * (1 - fx) + liveClosed[top + 4 + channel] * fx) * (1 - fy)
                            + (liveClosed[bottom + channel] * (1 - fx) + liveClosed[bottom + 4 + channel] * fx) * fy;
                        open += (closed - open) * eyeBlend;
                    }
                    if (smile > 0)
                    {
                        double happy = (liveHappy[top + channel] * (1 - fx) + liveHappy[top + 4 + channel] * fx) * (1 - fy)
                            + (liveHappy[bottom + channel] * (1 - fx) + liveHappy[bottom + 4 + channel] * fx) * fy;
                        open += (happy - open) * smile;
                    }
                    // Only the body uses the standing texture. The eyes, nose,
                    // muzzle and ears always retain the original seated face.
                    if (postureBlend > 0) open += (Sample(liveStanding, standX, standY, channel) - open) * postureBlend;
                    livePixels[offset + channel] = (byte)Math.Max(0, Math.Min(255, (int)(open + .5)));
                }
            }
        }
        var output = liveBitmap.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
        try { Marshal.Copy(livePixels, 0, output.Scan0, livePixels.Length); }
        finally { liveBitmap.UnlockBits(output); }
        if (!reduced)
            using (var overlay = Graphics.FromImage(liveBitmap)) DrawInteractionProp(overlay, viewportLeft, viewportTop, viewport);
        graphics.DrawImageUnscaled(liveBitmap, bounds.Location);
    }

    private void DrawInteractionProp(Graphics g, double left, double top, double viewport)
    {
        double age = livePose.InteractionAge;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (livePose.Interaction == DogInteraction.Treat && age < .72)
        {
            double t = Math.Max(0, Math.Min(1, age / .65));
            t = 1 - Math.Pow(1 - t, 3);
            float x = (float)(left + viewport * (.82 - .32 * t)), y = (float)(top + viewport * (.57 - .05 * t));
            int alpha = (int)(255 * Math.Min(1, age / .08) * Math.Max(0, Math.Min(1, (.72 - age) / .15)));
            using (var biscuit = new SolidBrush(Color.FromArgb(alpha, 203, 152, 85)))
            {
                float r = (float)(viewport * .024);
                g.FillRectangle(biscuit, x - r * 1.5f, y - r * .6f, r * 3, r * 1.2f);
                g.FillEllipse(biscuit, x - r * 2.2f, y - r, r * 1.5f, r * 2);
                g.FillEllipse(biscuit, x + r * .7f, y - r, r * 1.5f, r * 2);
            }
        }
        else if (livePose.Interaction == DogInteraction.Play && age < 2.5)
        {
            float x = (float)(left + viewport * (.19 + .13 * Math.Sin(age * Math.PI * 1.6)));
            float y = (float)(top + viewport * .94);
            float r = (float)(viewport * .043);
            int alpha = (int)(255 * Math.Min(1, age / .1) * Math.Min(1, (2.5 - age) / .25));
            using (var ball = new SolidBrush(Color.FromArgb(alpha, 80, 151, 164))) g.FillEllipse(ball, x - r, y - r * 2, r * 2, r * 2);
            using (var shine = new SolidBrush(Color.FromArgb(alpha, 193, 227, 218))) g.FillEllipse(shine, x - r * .6f, y - r * 1.7f, r * .7f, r * .6f);
        }
    }

    public void Dispose()
    {
        if (liveBitmap != null) liveBitmap.Dispose();
        foreach (var region in silhouettes) if (region != null) region.Dispose();
        image.Dispose();
    }
}

internal sealed class PixelCatAtlas : IDisposable
{
    internal const int LogicalWidth = 128;
    internal const int LogicalHeight = 85;
    private readonly Bitmap image;
    private readonly PixelCatAtlas expressions;
    internal bool HasExpressive { get { return expressions != null; } }
    private readonly int cellWidth, cellHeight;
    private readonly int renderHeight;
    private readonly int[] baseline = new int[16];
    private readonly Region[] silhouettes = new Region[16];

    internal PixelCatAtlas(string path) : this(path, false) { }

    private PixelCatAtlas(string path, bool extension)
    {
        using (var source = new Bitmap(path)) image = new Bitmap(source);
        if (image.Width % 4 != 0 || image.Height % 4 != 0)
        {
            image.Dispose();
            throw new InvalidDataException("Pixel cat atlas must have four columns and four rows.");
        }
        cellWidth = image.Width / 4;
        cellHeight = image.Height / 4;
        renderHeight = (int)Math.Round(LogicalWidth * cellHeight / (double)cellWidth);
        // Normalize only the ground contact. Never fit each pose independently:
        // that changes the character's size and produces silhouette jitter.
        for (int frame = 0; frame < 16; frame++)
        {
            silhouettes[frame] = BuildSilhouette(frame);
        }
        if (!extension)
        {
            string extra = Path.Combine(Path.GetDirectoryName(path), "cat-expressions.png");
            if (File.Exists(extra)) expressions = new PixelCatAtlas(extra, true);
        }
    }

    // Cache a sprite-region mask once at load, ignoring detached atlas fragments.
    // Source artwork stays untouched; all animation poses use the same scale.
    private Region BuildSilhouette(int frame)
    {
        int count = cellWidth * cellHeight;
        var alpha = new byte[count];
        var visited = new bool[count];
        var queue = new int[count];
        var largest = new List<int>();
        for (int y = 0; y < cellHeight; y++)
            for (int x = 0; x < cellWidth; x++)
                alpha[y * cellWidth + x] = image.GetPixel(frame % 4 * cellWidth + x, frame / 4 * cellHeight + y).A;
        for (int start = 0; start < count; start++)
        {
            if (visited[start] || alpha[start] < 128) continue;
            int read = 0, write = 1;
            queue[0] = start;
            visited[start] = true;
            while (read < write)
            {
                int p = queue[read++], x = p % cellWidth, y = p / cellWidth;
                for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = x + dx, ny = y + dy;
                    if (nx < 0 || ny < 0 || nx >= cellWidth || ny >= cellHeight) continue;
                    int n = ny * cellWidth + nx;
                    if (!visited[n] && alpha[n] >= 128) { visited[n] = true; queue[write++] = n; }
                }
            }
            if (write > largest.Count) largest = new List<int>(new ArraySegment<int>(queue, 0, write));
        }
        if (largest.Count == 0) throw new InvalidDataException("Pixel cat atlas contains an empty frame.");
        var mask = new bool[count];
        int bottom = 0;
        foreach (int p in largest) { mask[p] = true; if (alpha[p] >= 200) bottom = Math.Max(bottom, p / cellWidth); }
        baseline[frame] = bottom;
        using (var path = new GraphicsPath())
        {
            for (int y = 0; y < cellHeight; y++)
            {
                int x = 0;
                while (x < cellWidth)
                {
                    while (x < cellWidth && !mask[y * cellWidth + x]) x++;
                    int left = x;
                    while (x < cellWidth && mask[y * cellWidth + x]) x++;
                    if (x > left) path.AddRectangle(new Rectangle(left, y, x - left, 1));
                }
            }
            return new Region(path);
        }
    }

    internal static PixelCatAtlas TryLoad(string root)
    {
        string path = Path.Combine(root, "Assets", "cat_pixel", "cat-atlas.png");
        if (!File.Exists(path)) return null;
        try { return new PixelCatAtlas(path); }
        catch (ArgumentException) { return null; }
        catch (IOException) { return null; }
    }

    internal void Draw(Graphics g, Rectangle bounds, int frame, int scale)
    {
        if (frame >= 16 && expressions != null) { expressions.Draw(g, bounds, frame - 16, scale); return; }
        frame = Math.Max(0, Math.Min(15, frame));
        scale = Math.Max(1, scale);
        int width = LogicalWidth * scale, height = renderHeight * scale;
        int x = bounds.Left + (bounds.Width - width) / 2;
        int ground = (int)Math.Round((baseline[frame] + 1) * renderHeight / (double)cellHeight);
        int y = bounds.Bottom - 2 * scale - ground * scale;
        GraphicsState state = g.Save();
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.SmoothingMode = SmoothingMode.None;
        using (var clip = silhouettes[frame].Clone())
        using (var transform = new Matrix(width / (float)cellWidth, 0, 0, height / (float)cellHeight, x, y))
        {
            clip.Transform(transform);
            g.SetClip(clip, CombineMode.Intersect);
        }
        using (var attributes = new ImageAttributes())
        {
            attributes.SetWrapMode(WrapMode.Clamp);
            g.DrawImage(image, new Rectangle(x, y, width, height), frame % 4 * cellWidth, frame / 4 * cellHeight, cellWidth, cellHeight, GraphicsUnit.Pixel, attributes);
        }
        g.Restore(state);
    }

    public void Dispose()
    {
        image.Dispose();
        foreach (var region in silhouettes) if (region != null) region.Dispose();
        if (expressions != null) expressions.Dispose();
    }
}
