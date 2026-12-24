using System;
using System.IO;
using System.Drawing;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

internal static class LanguageTest
{
    private static bool HasChinese(Control control)
    {
        if (System.Text.RegularExpressions.Regex.IsMatch(control.Text ?? "", "[\u3400-\u9fff]")) return true;
        foreach (Control child in control.Controls) if (HasChinese(child)) return true;
        return false;
    }
    private static object Field(object o, string name) { return o.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(o); }
    private static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
    private static async Task WaitFor(WebView2 view, string language)
    {
        for (int i = 0; i < 200; i++)
        {
            if (view.CoreWebView2 != null)
            {
                string ready = await view.ExecuteScriptAsync("!!window.setAppState && document.documentElement.lang==='" + language + "' && document.getElementById('time').textContent!=='30:00'");
                if (ready == "true") return;
            }
            await Task.Delay(100);
        }
        throw new Exception("Language page did not become ready: " + language);
    }
    [STAThread]
    public static int Main()
    {
        Application.EnableVisualStyles();
        int result = 1;
        ReminderContext app = null;
        var host = new Form { Size = new Size(1, 1), ShowInTaskbar = false, Location = new Point(-3000, -3000), StartPosition = FormStartPosition.Manual };
        host.Shown += async (_, __) =>
        {
            try
            {
                Check(L10n.Normalize("unknown") == "zh-CN", "Unsupported language fallback");
                Check(L10n.T("开始计时") == "开始计时", "Default must remain Chinese");
                app = new ReminderContext(true);
                string settings = (string)Field(app, "settingsPath");
                Check(settings.Contains("UpYouGoLanguageTest-"), "Test must use isolated settings");
                var form = (MainForm)Field(app, "mainForm");
                var view = (WebView2)Field(form, "webView");
                form.Show();
                app.DemoOverdue();
                await WaitFor(view, "zh-CN");
                app.Start(); await Task.Delay(150);
                using (var file = File.Create(Path.Combine(Path.GetDirectoryName(settings), "chinese-main.png"))) await view.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, file);
                await view.ExecuteScriptAsync("openSchedule()");
                using (var file = File.Create(Path.Combine(Path.GetDirectoryName(settings), "chinese-settings.png"))) await view.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, file);
                await view.ExecuteScriptAsync("closeSchedule()");
                app.DemoOverdue(); await WaitFor(view, "zh-CN");
                app.ShowStatistics();
                var stats = (StatisticsForm)Field(app, "statisticsForm");
                await view.ExecuteScriptAsync("document.getElementById('petSettingsBtn').click()");
                await Task.Delay(150);
                var chinesePets = (PetSettingsForm)Field(app, "petSettingsForm");
                Check(chinesePets != null && chinesePets.Visible && chinesePets.Text == "桌宠设置", "Chinese main panel pet settings bridge");
                using (var picture = new Bitmap(chinesePets.Width, chinesePets.Height)) { chinesePets.DrawToBitmap(picture, new Rectangle(Point.Empty, chinesePets.Size)); picture.Save(Path.Combine(Path.GetDirectoryName(settings), "chinese-pets.png")); }
                chinesePets.Close();
                object clock = Field(app, "sessionClock");
                object started = Field(clock, "started");
                await view.ExecuteScriptAsync("document.getElementById('languageSelect').value='en';document.getElementById('languageSelect').dispatchEvent(new Event('change'))");
                await WaitFor(view, "en");
                await view.ExecuteScriptAsync("document.getElementById('petSettingsBtn').click()");
                await System.Threading.Tasks.Task.Delay(300);
                var petSettings = (PetSettingsForm)Field(app, "petSettingsForm");
                Check(petSettings != null && petSettings.Visible && petSettings.Text == "Pet settings", "Main panel pet settings bridge");
                Check(!HasChinese(petSettings), "English pet settings contain untranslated UI");
                using (var picture = new System.Drawing.Bitmap(petSettings.Width, petSettings.Height)) { petSettings.DrawToBitmap(picture, new System.Drawing.Rectangle(System.Drawing.Point.Empty, petSettings.Size)); picture.Save(Path.Combine(Path.GetDirectoryName(settings), "english-pets.png")); }
                petSettings.Close();
                Check(Equals(started, Field(clock, "started")), "Language change reset the timer");
                Check(app.IsRunning, "Language change paused the timer");
                Check(File.ReadAllText(settings).Contains("language=en"), "Language was not saved");
                Check(stats.Text == "UpYouGo · Time statistics", "Open statistics title not translated");
                Check(((ComboBox)Field(stats, "period")).Items[0].ToString() == "Day · hourly", "Statistics periods not translated");
                string ui = await view.ExecuteScriptAsync("(()=>{openSchedule();return document.getElementById('saveSchedule').textContent==='Save' && document.querySelector('#days label').textContent==='Sun' && document.querySelector('#sitSegs button').textContent==='2 min' && document.getElementById('status').textContent==='Time to stand up' && !/[\\u3400-\\u9fff]/.test(document.querySelector('.modal').innerText);})()");
                Check(ui == "true", "English UI has missing translations: " + ui);
                string layout = await view.ExecuteScriptAsync("(()=>{const title=document.querySelector('.app-title').getBoundingClientRect(),select=document.getElementById('languageSelect').getBoundingClientRect();const days=[...document.querySelectorAll('.day')];return select.left>150 && document.documentElement.scrollWidth===document.documentElement.clientWidth && days.every(d=>d.scrollWidth<=d.clientWidth);})()");
                Check(layout == "true", "English UI overflow");
                using (var file = File.Create(Path.Combine(Path.GetDirectoryName(settings), "english-settings.png"))) await view.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, file);
                await view.ExecuteScriptAsync("closeSchedule()");
                using (var file = File.Create(Path.Combine(Path.GetDirectoryName(settings), "english-main.png"))) await view.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, file);
                var companion = (CompanionForm)Field(app, "companionForm");
                Check(companion.ContextMenuStrip.Items[0].Text == "Show panel", "Cat menu not translated");
                var bubble = (OverlayForm)Field(app, "overlayForm");
                Check(((Control)Field(bubble, "confirmButton")).Text == "I am standing", "Bubble action not translated");
                using (var bitmap = new Bitmap(bubble.Width, bubble.Height)) { bubble.DrawToBitmap(bitmap, bubble.ClientRectangle); bitmap.Save(Path.Combine(Path.GetDirectoryName(settings), "english-bubble.png")); }
                app.SetLanguage("zh-CN");
                await WaitFor(view, "zh-CN");
                Check(stats.Text == "起身啦 · 时间统计 | UpYouGo", "Statistics did not switch back");
                Check(companion.ContextMenuStrip.Items[0].Text == "显示面板", "Cat menu did not switch back");
                Check(Equals(started, Field(clock, "started")), "Switching back reset timer");
                app.SetLanguage("en");
                await WaitFor(view, "en");
                L10n.Language = "zh-CN";
                typeof(ReminderContext).GetMethod("LoadSettings", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(app, null);
                Check(L10n.Language == "en", "Saved language not restored");
                Console.WriteLine("PASS: language defaults, UI bridge, persistence/reload, running timer continuity, bilingual round trip, open statistics, cat menu, reminder bubble and layout.");
                Console.WriteLine("Screenshots: " + Path.GetDirectoryName(settings));
                result = 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); }
            finally { if (app != null) app.ExitApp(); host.Close(); }
        };
        Application.Run(host);
        host.Dispose();
        return result;
    }
}
