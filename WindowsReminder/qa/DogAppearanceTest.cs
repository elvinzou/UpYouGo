using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using System.Windows.Forms;

internal static class DogAppearanceTest
{
    private static int checks;
    private static void Check(bool ok, string label) { if (!ok) throw new Exception(label); checks++; }
    private static void Set(object obj, string field, object value) { obj.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(obj, value); }
    private static T Get<T>(object obj, string field) { return (T)obj.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(obj); }
    private static object Call(object obj, string method, params object[] args) { return obj.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(obj, args); }

    [STAThread]
    public static int Main()
    {
        Application.EnableVisualStyles();
        string dir = Path.Combine(Path.GetTempPath(), "upyougo-dog-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var app = (ReminderContext)FormatterServices.GetUninitializedObject(typeof(ReminderContext));
        Set(app, "sessionClock", new SessionClock()); Set(app, "quiet", new QuietPeriod());
        Set(app, "statistics", new ActivityStatistics(Path.Combine(dir, "hours.csv"), DateTime.Now));
        Set(app, "calendar", new ChinaWorkCalendar(dir)); Set(app, "lastCalendarSync", DateTime.Today);
        Set(app, "settingsPath", Path.Combine(dir, "settings.ini"));
        Set(app, "workDayMask", 127); Set(app, "workStartMinutes", 0); Set(app, "workEndMinutes", 1440);
        Set(app, "sittingSeconds", 1800); Set(app, "standingSeconds", 600); Set(app, "lastScheduleActive", true);
        var tray = new NotifyIcon { ContextMenuStrip = new ContextMenuStrip() };
        Set(app, "trayIcon", tray);
        var form = new CompanionForm(app);
        Set(app, "companionForm", form);
        Get<Timer>(form, "animationTimer").Stop();
        try
        {
            Check(Get<ReferenceDogSprites>(form, "referenceDog") != null, "dog artwork loads from packaged asset path");
            CheckPostureAnimations(Get<ReferenceDogSprites>(form, "referenceDog"), dir);
            CheckPosturePreview(app.Pets.Find("reference-dog"), dir);
            ProbeReportedRegressions(form, Get<ReferenceDogSprites>(form, "referenceDog"));
            for (int frame = 0; frame < 16; frame++)
            {
                using (var image = new Bitmap(160, 160))
                using (var g = Graphics.FromImage(image))
                {
                    Get<ReferenceDogSprites>(form, "referenceDog").Draw(g, new Rectangle(0, 0, 160, 160), frame);
                    bool margin = true; int visible = 0;
                    for (int y = 0; y < 160; y++) for (int x = 0; x < 160; x++)
                    {
                        if (image.GetPixel(x, y).A < 64) continue;
                        visible++;
                        if (x < 3 || y < 3 || x >= 157 || y >= 157) margin = false;
                    }
                    Check(margin && visible > 2000, "complete visible pose with transparent ear/paw margins: " + frame);
                }
            }
            Check(app.CompanionAppearance == "pixel-cat" && form.Size == new Size(128, 100), "existing settings keep original cat");
            var clock = Get<SessionClock>(app, "sessionClock");
            clock.Restart(DateTime.Now.AddSeconds(-25));
            object started = Get<object>(clock, "started");
            app.SetCompanionAppearance("reference-dog");
            Check(app.IsRunning && Equals(started, Get<object>(clock, "started")) && app.Phase == ReminderPhase.Sitting, "switch preserves running clock and posture");
            Check(form.Height == 112 && form.Width >= 112, "native container leaves room for a compact undistorted dog viewport");
            Check(Get<Timer>(form, "animationTimer").Interval == 15, "dog timer avoids rounding 16 ms to two Windows timer ticks");
            Check(File.ReadAllText(Path.Combine(dir, "settings.ini")).Contains("companionAppearance=reference-dog"), "dog selection persists");
            using (var menu = form.BuildAppearanceMenu()) Check(((ToolStripMenuItem)menu.DropDownItems[1]).Checked, "appearance menu reflects selected dog");
            L10n.Language = "en";
            using (var menu = form.BuildAppearanceMenu()) Check(menu.Text == "Pet appearance" && menu.DropDownItems[1].Text == "Jiu Qian Sui", "appearance menu translates");
            L10n.Language = "zh-CN";
            Call(form, "TriggerTouchReaction");
            Check(Get<PixelCatMotion>(form, "pixelMotion").CurrentAction == PixelCatMotion.Action.Touch, "native dog click reaches petting clip");
            form.UpdateDisplay(new ReminderSnapshot(ReminderProductState.StandDue, ReminderPhase.Sitting, true, true, true, 0, 10, 1800, 600, 0, 1440, 127, 0, 1, DateTime.UtcNow));
            var motion = Get<PixelCatMotion>(form, "pixelMotion");
            Check(PixelCatPreferences.ReducedMotion || motion.CurrentAction == PixelCatMotion.Action.Stretch, "stand reminder reaches dog standing clip");
            Call(form, "TriggerTouchReaction");
            Check(motion.CurrentAction != PixelCatMotion.Action.Touch, "petting cannot override a due reminder");
            form.UpdateDisplay(new ReminderSnapshot(ReminderProductState.Standing, ReminderPhase.Standing, true, true, false, 600, 0, 1800, 600, 0, 1440, 127, 0, 2, DateTime.UtcNow));
            Check(motion.Frame == 0, "confirmation returns dog to calm pose");
            motion.Configure(true, false, 0); motion.Advance(100);
            Check(motion.Frame == 0, "reduced motion disables autonomous dog animation");
            motion.TouchAt(101); motion.Advance(102);
            Check(motion.Frame == 0, "static reduced-motion touch clears");
            var dogMotion = new PixelCatMotion(42) { Canine = true, Expressive = false };
            dogMotion.SetReminder(2, 0);
            Check(dogMotion.Frame == 11, "sit reminder starts from natural standing pose");
            dogMotion.Advance(2);
            Check(dogMotion.Frame == 0, "sit reminder settles back down");
            dogMotion.SetReminder(0, 3); dogMotion.SetAttention(true);
            Check(dogMotion.Frame == 12, "dog hover uses attentive pose rather than cat stretch");
            CheckLiveMotion(Get<ReferenceDogSprites>(form, "referenceDog"), dir);
            CheckHappyInteractions(form, Get<ReferenceDogSprites>(form, "referenceDog"));
            RenderPreview(form, dir);
            app.SetCompanionAppearance("pixel-cat");
            Check(form.Size == new Size(128, 100) && Get<PixelCatMotion>(form, "pixelMotion").Expressive, "switch restores expressive cat renderer");
            Set(app, "companionAppearance", null); Call(app, "LoadSettings");
            Check(app.CompanionAppearance == "pixel-cat", "saved cat choice reloads");
            File.WriteAllText(Path.Combine(dir, "settings.ini"), "companionAppearance=reference-dog\n");
            Call(app, "LoadSettings"); form.ApplyAppearance();
            Check(Get<PixelCatMotion>(form, "pixelMotion").Canine, "saved dog choice reloads on launch");
            Set(app, "settingsPath", dir);
            bool failed = false;
            try { app.SetCompanionAppearance("pixel-cat"); } catch (IOException) { failed = true; } catch (UnauthorizedAccessException) { failed = true; }
            Check(failed && app.CompanionAppearance == "reference-dog" && form.Height == 112, "save failure keeps current dog and preference");
            Check(ReferenceDogSprites.TryLoad(dir) == null, "missing dog asset falls back without crashing");
            Set(app, "settingsPath", Path.Combine(dir, "settings.ini"));
            CheckNativePresentation(form, Get<ReferenceDogSprites>(form, "referenceDog"), dir);
            Console.WriteLine("PASS: " + checks + " dog appearance checks; isolated data: " + dir);
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine("FAIL after " + checks + ": " + error); return 1; }
        finally
        {
            L10n.Language = "zh-CN";
            Get<Timer>(form, "animationTimer").Dispose();
            form.Dispose(); tray.Dispose();
        }
    }

    private static Rectangle VisibleBounds(Bitmap image)
    {
        int left = image.Width, top = image.Height, right = -1, bottom = -1;
        for (int y = 0; y < image.Height; y++) for (int x = 0; x < image.Width; x++)
        {
            if (image.GetPixel(x, y).A < 96) continue;
            left = Math.Min(left, x); top = Math.Min(top, y); right = Math.Max(right, x); bottom = Math.Max(bottom, y);
        }
        return Rectangle.FromLTRB(left, top, right + 1, bottom + 1);
    }

    private static void ProbeReportedRegressions(CompanionForm form, ReferenceDogSprites sprites)
    {
        // Both failures in v2 escaped because tests only rendered square
        // bitmaps without creating a real HWND. Windows widened it to 136x112.
        Set(Get<ReminderContext>(form, "app"), "companionAppearance", "reference-dog");
        form.ApplyAppearance();
        IntPtr handle = form.Handle;
        Console.WriteLine("Real HWND client: " + form.ClientSize.Width + "x" + form.ClientSize.Height);
        Console.WriteLine("Windows reduced motion: " + PixelCatPreferences.ReducedMotion);
        bool correctRatio;
        using (var square = new Bitmap(112, 112))
        using (var native = new Bitmap(form.ClientSize.Width, form.ClientSize.Height))
        using (var gs = Graphics.FromImage(square))
        using (var gn = Graphics.FromImage(native))
        {
            sprites.ResetLive(); sprites.DrawLive(gs, new Rectangle(0, 0, 112, 112), 0, PixelCatMotion.Action.Rest, true, false, false, false);
            sprites.ResetLive(); sprites.DrawLive(gn, new Rectangle(Point.Empty, native.Size), 0, PixelCatMotion.Action.Rest, true, false, false, false);
            var a = VisibleBounds(square); var b = VisibleBounds(native);
            double ratioDelta = Math.Abs(b.Width / (double)b.Height / (a.Width / (double)a.Height) - 1);
            correctRatio = ratioDelta < .03;
            Console.WriteLine("Native vs square artwork aspect error: " + (ratioDelta * 100).ToString("F2") + "%");
            Check(Math.Abs(b.Height - a.Height) <= 1, "native window keeps compact dog height");
        }
        var pose = new DogLivePose();
        pose.Update(0, PixelCatMotion.Action.Touch, false, false, false, false);
        for (int i = 1; i <= 9; i++) pose.Update(i / 60.0, PixelCatMotion.Action.Touch, false, false, false, false);
        Console.WriteLine("Head response at 150 ms: " + pose.HeadAngle.ToString("F2") + " degrees");
        bool responsive = pose.HeadAngle >= 5;
        Set(Get<ReminderContext>(form, "app"), "companionAppearance", "pixel-cat"); form.ApplyAppearance();
        Check(correctRatio, "regression: creating a real HWND must not stretch the dog");
        Check(responsive, "regression: visible petting response within 150 ms");
    }

    private static void CheckLiveMotion(ReferenceDogSprites sprites, string dir)
    {
        var pose = new DogLivePose();
        pose.Update(0, PixelCatMotion.Action.Rest, false, false, false, false);
        double previous = 0, maxStep = 0, minAngle = 100, maxAngle = -100;
        for (int i = 1; i <= 240; i++)
        {
            var action = i < 60 || i >= 120 ? PixelCatMotion.Action.Rest : PixelCatMotion.Action.Touch;
            pose.Update(i / 60.0, action, false, false, false, false);
            maxStep = Math.Max(maxStep, Math.Abs(pose.HeadAngle - previous));
            previous = pose.HeadAngle;
            minAngle = Math.Min(minAngle, pose.HeadAngle); maxAngle = Math.Max(maxAngle, pose.HeadAngle);
        }
        Check(maxAngle - minAngle > 8 && maxStep < 3, "petting is visible and has no hard jump at action boundaries");
        pose.Reset(); pose.Update(0, PixelCatMotion.Action.Blink, false, false, false, false);
        pose.Update(.09, PixelCatMotion.Action.Blink, false, false, false, false);
        Check(pose.Blink > .99, "blink smoothly reaches fully closed eyes");
        pose.Update(.20, PixelCatMotion.Action.Rest, false, false, false, false);
        Check(pose.Blink == 0, "blink reopens without swapping full body poses");
        pose.Update(.4, PixelCatMotion.Action.Touch, false, false, false, false);
        pose.Update(.5, PixelCatMotion.Action.Touch, false, false, false, false);
        double eyes = pose.Blink;
        pose.Update(.516, PixelCatMotion.Action.Rest, false, false, false, false);
        Check(pose.Blink > 0 && pose.Blink < eyes, "eyes ease open when petting finishes");
        double angle = pose.HeadAngle, breath = pose.Breath;
        pose.Update(10, PixelCatMotion.Action.Rest, false, true, false, false);
        Check(pose.HeadAngle == angle && pose.Breath == breath, "dragging freezes visual pose");
        pose.Update(11, PixelCatMotion.Action.Rest, true, false, false, false);
        Check(pose.HeadAngle == 0 && pose.Breath == 0 && pose.Blink == 0, "reduced motion produces a still base pose");
        using (var surface = new Bitmap(112, 112))
        using (var g = Graphics.FromImage(surface))
        {
            sprites.ResetLive();
            var watch = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < 120; i++)
            {
                g.Clear(Color.Transparent);
                sprites.DrawLive(g, new Rectangle(0, 0, 112, 112), i / 60.0,
                    i >= 30 && i < 90 ? PixelCatMotion.Action.Touch : PixelCatMotion.Action.Rest, false, false, false, false);
            }
            watch.Stop();
            Console.WriteLine("Continuous render benchmark: " + (watch.Elapsed.TotalMilliseconds / 120).ToString("F2") + " ms/frame (not a display FPS measurement).");
            surface.Save(Path.Combine(dir, "compact-dog.png"));
        }
        string animation = Path.Combine(dir, "motion-frames");
        Directory.CreateDirectory(animation);
        sprites.ResetLive();
        for (int i = 0; i < 180; i++)
        {
            using (var frame = new Bitmap(224, 224))
            using (var g = Graphics.FromImage(frame))
            {
                g.Clear(Color.FromArgb(241, 239, 234));
                var action = i >= 45 && i < 105 ? PixelCatMotion.Action.Touch : i >= 130 && i < 148 ? PixelCatMotion.Action.Blink : PixelCatMotion.Action.Rest;
                sprites.DrawLive(g, new Rectangle(56, 56, 112, 112), i / 60.0, action, false, false, false, false);
                frame.Save(Path.Combine(animation, i.ToString("D4") + ".png"));
            }
        }
        Console.WriteLine("Animation frames: " + animation);
    }

    private static void CheckNativePresentation(CompanionForm form, ReferenceDogSprites sprites, string dir)
    {
        var app = Get<ReminderContext>(form, "app");
        Set(app, "companionAppearance", "reference-dog"); form.ApplyAppearance();
        form.UpdateDisplay(new ReminderSnapshot(ReminderProductState.Sitting, ReminderPhase.Sitting, true, true, false, 1500, 0, 1800, 600, 0, 1440, 127, 0, 3, DateTime.UtcNow));
        form.Location = new Point(-4000, -4000);
        string frames = Path.Combine(dir, "native-frames"); Directory.CreateDirectory(frames);
        var times = new System.Collections.Generic.List<double>();
        var watch = new System.Diagnostics.Stopwatch();
        bool touched = false, touchedAgain = false, treated = false, played = false, stood = false, sat = false, cleared = false;
        Bitmap nativeIdle = null, nativeStanding = null, nativeSeated = null;
        object initialClock = Get<object>(Get<SessionClock>(app, "sessionClock"), "started");
        double triggerAt = 0, responseAt = -1, angleAtTouch = 0;
        form.DogPointerSource = () => watch.Elapsed.TotalSeconds < .35 || watch.Elapsed.TotalSeconds > 3.4
            ? new Point(form.Left - 1000, form.Top - 1000)
            : new Point(form.Left + form.Width / 2 + (int)(Math.Sin(watch.Elapsed.TotalSeconds * 2.1) * 24), form.Top + 30);
        var caption = new Font("Microsoft YaHei UI", 10, FontStyle.Regular, GraphicsUnit.Pixel);
        Action<double> observe = time =>
        {
            double elapsed = watch.Elapsed.TotalSeconds;
            times.Add(elapsed);
            if (nativeIdle == null) nativeIdle = new Bitmap(Get<Bitmap>(sprites, "liveBitmap"));
            if (stood && !sat && Get<DogLivePose>(sprites, "livePose").Standing >= .99 && nativeStanding == null) nativeStanding = new Bitmap(Get<Bitmap>(sprites, "liveBitmap"));
            if (sat && Get<DogLivePose>(sprites, "livePose").Standing <= .01 && nativeSeated == null) nativeSeated = new Bitmap(Get<Bitmap>(sprites, "liveBitmap"));
            if (touched && responseAt < 0 && Get<PixelCatMotion>(form, "pixelMotion").CurrentAction == PixelCatMotion.Action.Touch
                && Math.Abs(Get<DogLivePose>(sprites, "livePose").HeadAngle - angleAtTouch) >= 5) responseAt = elapsed;
            using (var bitmap = new Bitmap(264, 200))
            using (var g = Graphics.FromImage(bitmap))
            {
                g.Clear(Color.FromArgb(241, 239, 234));
                // Copy the actual texture just submitted to UpdateLayeredWindow;
                // do not call DrawCat a second time or advance animation here.
                g.DrawImageUnscaled(Get<Bitmap>(sprites, "liveBitmap"), 64, 32);
                string scene = elapsed < .35 ? "等待主人" : elapsed < 1.55 ? "鼠标靠近：看向主人" : elapsed < 2.1 ? "摸摸：开心回应" : elapsed < 3.8 ? "连续摸摸：继续开心" : elapsed < 6 ? "给零食" : elapsed < 8.7 ? "玩一会儿" : elapsed < 10.8 ? "九千岁 · 起身提醒" : elapsed < 12.7 ? "九千岁 · 坐下提醒" : "提醒结束 · 恢复待机";
                g.DrawString(scene, caption, Brushes.DimGray, 12, 172);
                bitmap.Save(Path.Combine(frames, (times.Count - 1).ToString("D4") + ".png"));
            }
        };
        form.FramePresented += observe;
        try
        {
            // Use the same WinForms message pump as production. A DoEvents +
            // Thread.Sleep(1) loop adds a Windows timer-quantum delay itself.
            using (var loop = new ApplicationContext())
            using (var sentinel = new Timer { Interval = 25 })
            {
                sentinel.Tick += (_, __) =>
                {
                    if (!touched && watch.Elapsed.TotalSeconds >= 1.55)
                    {
                        angleAtTouch = Get<DogLivePose>(sprites, "livePose").HeadAngle;
                        touched = true; triggerAt = watch.Elapsed.TotalSeconds; Call(form, "TriggerTouchReaction");
                    }
                    if (!touchedAgain && watch.Elapsed.TotalSeconds >= 2.1) { touchedAgain = true; Call(form, "TriggerTouchReaction"); }
                    if (!treated && watch.Elapsed.TotalSeconds >= 3.8) { treated = true; Call(form, "TriggerDogInteraction", DogInteraction.Treat); }
                    if (!played && watch.Elapsed.TotalSeconds >= 6) { played = true; Call(form, "TriggerDogInteraction", DogInteraction.Play); }
                    if (!stood && watch.Elapsed.TotalSeconds >= 8.7)
                    {
                        stood = true;
                        form.UpdateDisplay(new ReminderSnapshot(ReminderProductState.StandDue, ReminderPhase.Sitting, true, true, true, 0, 5, 1800, 600, 0, 1440, 127, 0, 4, DateTime.UtcNow));
                    }
                    if (!sat && watch.Elapsed.TotalSeconds >= 10.8)
                    {
                        sat = true;
                        form.UpdateDisplay(new ReminderSnapshot(ReminderProductState.SitDue, ReminderPhase.Standing, true, true, true, 0, 5, 1800, 600, 0, 1440, 127, 0, 5, DateTime.UtcNow));
                    }
                    if (!cleared && watch.Elapsed.TotalSeconds >= 12.7)
                    {
                        cleared = true;
                        form.UpdateDisplay(new ReminderSnapshot(ReminderProductState.Sitting, ReminderPhase.Sitting, true, true, false, 1500, 0, 1800, 600, 0, 1440, 127, 0, 6, DateTime.UtcNow));
                    }
                    if (watch.Elapsed.TotalSeconds >= 13.4) loop.ExitThread();
                };
                watch.Start(); form.Show(); Get<Timer>(form, "animationTimer").Start(); sentinel.Start();
                Application.Run(loop);
                sentinel.Stop();
            }
        }
        finally { Get<Timer>(form, "animationTimer").Stop(); form.FramePresented -= observe; form.Hide(); form.DogPointerSource = null; caption.Dispose(); }
        if (!PixelCatPreferences.ReducedMotion)
        {
            Check(times.Count >= 20, "native window presents continuous animation under real UI timer");
            Check(responseAt >= triggerAt && responseAt - triggerAt < .20, "real native touch response reaches visible pose within 200 ms");
        }
        using (nativeIdle) using (nativeStanding) using (nativeSeated)
        {
            Check(nativeStanding != null && BodyDifference(nativeIdle, nativeStanding) > 100, "real native stand reminder changes the presented torso and legs");
            Check(nativeSeated != null && BodyDifference(nativeStanding, nativeSeated) > 100, "real native sit reminder lowers the presented body");
        }
        Check(Equals(initialClock, Get<object>(Get<SessionClock>(app, "sessionClock"), "started")), "reminder animations leave the running clock unchanged");
        if (times.Count > 1)
        {
            double fps = (times.Count - 1) / (times[times.Count - 1] - times[0]);
            Console.WriteLine("Native presentation: " + times.Count + " frames; " + fps.ToString("F1") + " samples/s; touch response " + ((responseAt - triggerAt) * 1000).ToString("F0") + " ms.");
            File.WriteAllText(Path.Combine(dir, "native-fps.txt"), fps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
            using (var timing = new StreamWriter(Path.Combine(dir, "native-timings.csv")))
            {
                timing.WriteLine("frame,seconds");
                for (int i = 0; i < times.Count; i++) timing.WriteLine(i + "," + times[i].ToString("F6", System.Globalization.CultureInfo.InvariantCulture));
            }
        }
        Console.WriteLine("Native presentation frames: " + frames);
    }

    private static void CheckHappyInteractions(CompanionForm form, ReferenceDogSprites sprites)
    {
        var pose = new DogLivePose();
        pose.PointAt(.8, -.25, 1);
        pose.Update(0, PixelCatMotion.Action.Rest, false, false, false, false);
        pose.Update(.15, PixelCatMotion.Action.Rest, false, false, false, false);
        Check(pose.Interaction == DogInteraction.Greeting && pose.MouthOpen > .7 && pose.EarPerk > .6, "nearby owner elicits alert ears and a happy greeting");
        Check(pose.GazeX > .5 && pose.GazeY < 0, "eyes follow the owner's position");
        pose.Interact(DogInteraction.Pet, .3);
        double maxPaw = 0, maxSway = 0, maxSmile = 0;
        for (int i = 1; i <= 100; i++)
        {
            double now = .3 + i / 60.0;
            pose.Update(now, PixelCatMotion.Action.Rest, false, false, false, false);
            maxPaw = Math.Max(maxPaw, pose.PawLift); maxSway = Math.Max(maxSway, Math.Abs(pose.BodySway)); maxSmile = Math.Max(maxSmile, pose.MouthOpen);
        }
        Check(maxPaw > .35 && maxSway > .005 && maxSmile > .9, "petting coordinates smile, invitation paw and body wiggle");
        Check(pose.Blink < .5, "happy eyes remain bright instead of staying shut");
        pose.Interact(DogInteraction.Pet, 2.0); pose.Update(2.1, PixelCatMotion.Action.Rest, false, false, false, false);
        double age = pose.InteractionAge;
        pose.Interact(DogInteraction.Pet, 2.15); pose.Update(2.2, PixelCatMotion.Action.Rest, false, false, false, false);
        Check(pose.InteractionAge > age && pose.Joy > .8, "repeated petting extends affection without restarting the gesture");
        pose.Interact(DogInteraction.Play, 2.3);
        double playBounce = 0, playPaw = 0;
        for (int i = 1; i <= 60; i++)
        {
            pose.Update(2.3 + i / 60.0, PixelCatMotion.Action.Rest, false, false, false, false);
            playBounce = Math.Max(playBounce, pose.Bounce); playPaw = Math.Max(playPaw, pose.PawLift);
        }
        Check(pose.Interaction == DogInteraction.Play && playPaw > .6 && playBounce > .01, "playing elicits a stronger whole-body response");
        pose.Interact(DogInteraction.Treat, 3.4); pose.Update(3.9, PixelCatMotion.Action.Rest, false, false, false, false);
        Check(pose.Interaction == DogInteraction.Treat && pose.MouthOpen > .3, "treat interaction uses the real happy mouth texture");
        pose.Update(4, PixelCatMotion.Action.Stretch, false, false, false, true);
        Check(pose.Interaction == DogInteraction.None, "due reminder interrupts play and removes toy/treat props");
        pose.Interact(DogInteraction.Pet, 4.1); pose.Update(4.2, PixelCatMotion.Action.Rest, true, false, false, false);
        Check(pose.MouthOpen == 1 && pose.BodySway == 0 && pose.PawLift == 0 && pose.Bounce == 0, "reduced motion retains a happy static expression without body movement");
        var app = Get<ReminderContext>(form, "app"); var clock = Get<SessionClock>(app, "sessionClock");
        object started = Get<object>(clock, "started"); var phase = app.Phase;
        Call(form, "TriggerDogInteraction", DogInteraction.Treat);
        Check(Get<DogLivePose>(sprites, "livePose").Interaction == DogInteraction.Treat, "native treat command reaches social animation");
        Call(form, "TriggerDogInteraction", DogInteraction.Play);
        Check(Get<DogLivePose>(sprites, "livePose").Interaction == DogInteraction.Play, "native play command reaches social animation");
        Check(Equals(started, Get<object>(clock, "started")) && phase == app.Phase, "social interactions do not reset posture or timer");
        L10n.Language = "en"; form.RefreshLanguage();
        bool treatMenu = false, playMenu = false;
        foreach (ToolStripItem item in form.ContextMenuStrip.Items) { treatMenu |= item.Text == "Give a treat"; playMenu |= item.Text == "Play together"; }
        Check(treatMenu && playMenu, "new social commands are discoverable and translated");
        L10n.Language = "zh-CN"; form.RefreshLanguage();
        form.UpdateDisplay(new ReminderSnapshot(ReminderProductState.StandDue, ReminderPhase.Sitting, true, true, true, 0, 10, 1800, 600, 0, 1440, 127, 0, 3, DateTime.UtcNow));
        Call(form, "TriggerDogInteraction", DogInteraction.Play);
        Check(Get<DogLivePose>(sprites, "livePose").Interaction == DogInteraction.None, "native play command cannot interrupt an active reminder");
        form.UpdateDisplay(new ReminderSnapshot(ReminderProductState.Sitting, ReminderPhase.Sitting, true, true, false, 1500, 0, 1800, 600, 0, 1440, 127, 0, 4, DateTime.UtcNow));
    }

    private static double BodyDifference(Bitmap first, Bitmap second)
    {
        double difference = 0;
        for (int y = (int)(first.Height * .62); y < first.Height * .96; y++)
            for (int x = 0; x < first.Width; x++)
            {
                Color a = first.GetPixel(x, y), b = second.GetPixel(x, y);
                difference += (Math.Abs(a.A - b.A) + Math.Abs(a.R * a.A / 255 - b.R * b.A / 255) + Math.Abs(a.G * a.A / 255 - b.G * b.A / 255) + Math.Abs(a.B * a.A / 255 - b.B * b.A / 255)) / 1020.0;
            }
        return difference;
    }

    private static void CheckPostureAnimations(ReferenceDogSprites sprites, string dir)
    {
        using (var reference = new Bitmap(1024, 300)) using (var g = Graphics.FromImage(reference))
        {
            g.Clear(Color.FromArgb(242, 242, 237));
            int[] poses = { 0, 8, 9, 11 };
            for (int i = 0; i < poses.Length; i++) { sprites.Draw(g, new Rectangle(i * 256, 30, 256, 256), poses[i]); g.DrawString("Original pose " + poses[i], SystemFonts.MessageBoxFont, Brushes.Black, i * 256 + 20, 10); }
            reference.Save(Path.Combine(dir, "posture-source-poses.png"));
        }
        double standDifference = 0, sitDifference = 0;
        foreach (var action in new[] { PixelCatMotion.Action.Stretch, PixelCatMotion.Action.Settle })
        {
            sprites.ResetLive();
            using (var baseline = new Bitmap(112, 112)) using (var bg = Graphics.FromImage(baseline))
            using (var sample = new Bitmap(112, 112)) using (var g = Graphics.FromImage(sample))
            {
                sprites.DrawLive(bg, new Rectangle(0, 0, 112, 112), 0, PixelCatMotion.Action.Rest, false, false, false, false);
                double maximum = 0;
                for (int tick = 0; tick <= 120; tick++)
                {
                    g.Clear(Color.Transparent);
                    sprites.DrawLive(g, new Rectangle(0, 0, 112, 112), tick / 60.0, action, false, false, false, false, 1);
                    maximum = Math.Max(maximum, BodyDifference(baseline, sample));
                    if (tick == 36 || tick == 60 || tick == 90) sample.Save(Path.Combine(dir, action + "-" + tick + ".png"));
                }
                if (action == PixelCatMotion.Action.Stretch) standDifference = maximum; else sitDifference = maximum;
            }
        }
        Console.WriteLine("Reminder lower-body change: stand=" + standDifference.ToString("F1") + ", sit=" + sitDifference.ToString("F1") + "; diagnostic images: " + dir);
        Check(standDifference > 100, "stand preview must animate the torso and legs, not only the head");
        Check(sitDifference > 100, "sit preview must show a visible standing-to-seated body transition");
        var pose = new DogLivePose();
        pose.Update(0, PixelCatMotion.Action.Rest, false, false, false, true, 0, 1);
        pose.Update(1, PixelCatMotion.Action.Rest, false, false, false, true, 0, 1);
        Check(pose.Standing == 1, "real reminder works even when the cat scheduler is in Rest");
        pose.Update(10, PixelCatMotion.Action.Rest, false, false, false, true, 0, 1);
        Check(pose.Standing == 1, "stand endpoint holds throughout the due reminder");
        pose.Update(10.1, PixelCatMotion.Action.Rest, false, false, false, true, 0, 2);
        pose.Update(11.1, PixelCatMotion.Action.Rest, false, false, false, true, 0, 2);
        Check(pose.Standing == 0, "sit due reminder settles from a standing endpoint");
        pose.Reset(); pose.Update(0, PixelCatMotion.Action.Rest, true, false, false, true, 0, 1);
        Check(pose.Standing == 1 && pose.HeadAngle == 0 && pose.Breath == 0, "reduced-motion stand reminder shows the correct static posture");
        pose.Update(1, PixelCatMotion.Action.Rest, true, false, false, true, 0, 2);
        Check(pose.Standing == 0, "reduced-motion sit reminder shows the seated posture");
        pose.Reset(); pose.BeginPosture(1, 0); pose.Update(.3, PixelCatMotion.Action.Rest, false, false, false, false);
        double beforeDrag = pose.Standing;
        pose.Update(1.3, PixelCatMotion.Action.Rest, false, true, false, false);
        Check(pose.Standing == beforeDrag, "dragging freezes the posture animation");
        pose.Update(1.316, PixelCatMotion.Action.Rest, false, false, false, false);
        Check(Math.Abs(pose.Standing - beforeDrag) < .15, "dropping resumes without skipping the posture transition");
        pose.CancelPosture(1.32); pose.Interact(DogInteraction.Treat, 1.32); pose.Update(1.34, PixelCatMotion.Action.Rest, false, false, false, false);
        Check(pose.Interaction == DogInteraction.Treat, "a new preview interaction survives cancellation of a posture demo");
        using (var square = new Bitmap(112, 112)) using (var native = new Bitmap(136, 112))
        using (var gs = Graphics.FromImage(square)) using (var gn = Graphics.FromImage(native))
        {
            sprites.ResetLive(); sprites.DrawLive(gs, new Rectangle(0, 0, 112, 112), 0, PixelCatMotion.Action.Rest, true, false, false, true, 0, 1);
            sprites.ResetLive(); sprites.DrawLive(gn, new Rectangle(0, 0, 136, 112), 0, PixelCatMotion.Action.Rest, true, false, false, true, 0, 1);
            Rectangle a = VisibleBounds(square), b = VisibleBounds(native);
            Check(a.Size == b.Size && b.Left - a.Left == 12, "standing pose keeps a uniform scale in the Windows minimum-width container");
        }
        using (var seated = new Bitmap(112, 112)) using (var standing = new Bitmap(112, 112))
        using (var gs = Graphics.FromImage(seated)) using (var gt = Graphics.FromImage(standing))
        {
            sprites.ResetLive(); sprites.DrawLive(gs, new Rectangle(0, 0, 112, 112), 0, PixelCatMotion.Action.Rest, true, false, false, false);
            sprites.ResetLive(); sprites.DrawLive(gt, new Rectangle(0, 0, 112, 112), 0, PixelCatMotion.Action.Rest, true, false, false, true, 0, 1);
            double error = 0; int count = 0;
            for (int y = 23; y < 71; y++) for (int x = 34; x < 79; x++)
            {
                Color a = seated.GetPixel(x, y);
                double shifted = y + .065 * 112; int row = (int)shifted; double fraction = shifted - row;
                Color b = standing.GetPixel(x, row), c = standing.GetPixel(x, row + 1);
                error += (Math.Abs(a.R - b.R * (1 - fraction) - c.R * fraction) + Math.Abs(a.G - b.G * (1 - fraction) - c.G * fraction) + Math.Abs(a.B - b.B * (1 - fraction) - c.B * fraction)) / 3;
                count++;
            }
            Console.WriteLine("Registered face texture error: " + (error / count).ToString("F2") + "/255");
            Check(error / count < 12, "stand animation translates the original face without squashing or replacing it");
            Check(Math.Abs(VisibleBounds(seated).Bottom - VisibleBounds(standing).Bottom) <= 1, "posture endpoints keep the same floor contact");
        }
        sprites.ResetLive();
    }

    private static void CheckPosturePreview(PetDefinition definition, string dir)
    {
        string recording = Path.Combine(dir, "posture-preview-frames"); Directory.CreateDirectory(recording);
        int frameIndex = 0;
        foreach (string action in new[] { "stand", "sit" })
        {
            double now = 0;
            using (var preview = new PetPreview { Size = new Size(228, 132), AnimationTimeSource = () => now })
            using (var output = new Bitmap(228, 132))
            {
                Get<Timer>(preview, "timer").Stop(); preview.Select(definition); preview.DrawToBitmap(output, new Rectangle(Point.Empty, output.Size));
                var dog = Get<ReferenceDogSprites>(preview, "dog");
                using (var initial = new Bitmap(Get<Bitmap>(dog, "liveBitmap")))
                {
                    preview.Play(action); double peak = 0;
                    for (int i = 0; i <= 132; i++)
                    {
                        now = i / 60.0; Get<PixelCatMotion>(preview, "motion").Advance(now);
                        preview.DrawToBitmap(output, new Rectangle(Point.Empty, output.Size));
                        peak = Math.Max(peak, BodyDifference(initial, Get<Bitmap>(dog, "liveBitmap")));
                        using (var frame = new Bitmap(280, 180)) using (var g = Graphics.FromImage(frame))
                        {
                            g.Clear(Color.FromArgb(241, 246, 243)); g.DrawImageUnscaled(output, 26, 6);
                            g.DrawString("九千岁 · " + (action == "stand" ? "起身提醒试播" : "坐下提醒试播"), SystemFonts.MessageBoxFont, Brushes.DimGray, 36, 148);
                            frame.Save(Path.Combine(recording, (frameIndex++).ToString("D4") + ".png"));
                        }
                    }
                    Check(peak > 100, "actual settings preview Play(" + action + ") changes the rendered body");
                    Check(BodyDifference(initial, Get<Bitmap>(dog, "liveBitmap")) < peak * .1, "posture preview finishes in the original seated resting pose: " + action);
                }
            }
        }
        Console.WriteLine("Settings preview posture frames: " + recording);
    }

    private static void RenderPreview(CompanionForm form, string dir)
    {
        var sprites = Get<ReferenceDogSprites>(form, "referenceDog");
        using (var bitmap = new Bitmap(840, 340))
        using (var g = Graphics.FromImage(bitmap))
        using (var title = new Font("Microsoft YaHei UI", 17, FontStyle.Bold))
        using (var label = new Font("Microsoft YaHei UI", 12))
        {
            g.Clear(Color.FromArgb(241, 239, 234));
            g.DrawString("狗狗预览 v4 · 开心回应主人", title, Brushes.Black, 24, 20);
            string[] names = { "安静等待", "看见主人", "被摸后开心" };
            for (int i = 0; i < names.Length; i++)
            {
                sprites.ResetLive();
                int width = i == 0 ? 112 : form.ClientSize.Width;
                var rectangle = new Rectangle(80 + i * 265, 102, width, 112);
                if (i == 1) sprites.PointAt(.7, -.2, 1);
                for (int tick = 0; tick <= 24; tick++)
                {
                    using (var sample = new Bitmap(width, 112))
                    using (var sg = Graphics.FromImage(sample))
                    {
                        var action = i == 2 ? PixelCatMotion.Action.Touch : PixelCatMotion.Action.Rest;
                        sprites.DrawLive(sg, new Rectangle(0, 0, width, 112), tick / 60.0, action, false, false, false, false);
                        if (tick == 24) g.DrawImageUnscaled(sample, rectangle.Location);
                    }
                }
                g.DrawString(names[i], label, Brushes.DimGray, 64 + i * 265, 245);
            }
            g.DrawString("靠近看向你，摸摸会笑、扭身和抬前爪；右键可给零食或陪它玩。", label, Brushes.DimGray, 24, 298);
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "qa", "dog-appearance-preview.png");
            bitmap.Save(path);
            Console.WriteLine("Preview: " + path);
        }
    }
}
