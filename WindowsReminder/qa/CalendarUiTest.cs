using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

internal static class CalendarUiTest
{
    [STAThread]
    public static int Main()
    {
        Application.EnableVisualStyles();
        int result = 1;
        string temp = Path.Combine(Path.GetTempPath(), "lumbar-calendar-ui-" + Guid.NewGuid().ToString("N"));
        var form = new Form { Size = new Size(442, 830), StartPosition = FormStartPosition.Manual, Location = new Point(-3000, -3000) };
        var view = new WebView2 { Dock = DockStyle.Fill };
        form.Controls.Add(view);
        var timeout = new Timer { Interval = 30000 };
        timeout.Tick += (_, __) => { Console.Error.WriteLine("FAIL: UI test timed out"); form.Close(); };
        form.Shown += async (_, __) =>
        {
            try
            {
                var environment = await CoreWebView2Environment.CreateAsync(null, temp);
                await view.EnsureCoreWebView2Async(environment);
                view.CoreWebView2.NavigationCompleted += async (sender, e) =>
                {
                    try
                    {
                        if (!e.IsSuccess) throw new Exception("navigation failed");
                        string state = "{running:true,overdue:false,phase:'sitting',status:'距离起身还有',sub:'久坐中',caption:'到点后会自动提醒',time:'29:59',toggleText:'暂停计时',phaseText:'我站起来了',sitting:30,standing:10,progress:.1,scheduleActive:true,workStart:540,workEnd:1110,workDays:62,chinaCalendar:true,todayOverride:0,calendarInfo:'2026-09-20 · 调休上班',calendarSync:'2026 年日历已内置，可离线使用'}";
                        string main = await view.ExecuteScriptAsync("(()=>{window.setAppState(" + state + ");return document.getElementById('calendarInfo').textContent.includes('调休上班')&&document.querySelector('footer').getBoundingClientRect().bottom<=innerHeight;})()");
                        if (main != "true") throw new Exception("main panel calendar status/layout: " + main);
                        if (typeof(MainForm).Assembly.GetType("HardwareDisplayBridge") != null || typeof(MainForm).Assembly.GetType("DeviceSimulatorForm") != null)
                            throw new Exception("hardware types still included");
                        string removed = await view.ExecuteScriptAsync("!document.getElementById('deviceBtn') && !document.body.textContent.includes('小屏') && !!document.querySelector('.statistics-entry') && !!document.getElementById('quietBtn') && !!document.getElementById('startupEnabled') && !!document.getElementById('autoTimer')");
                        if (removed != "true") throw new Exception("hardware entry remains or statistics entry missing");
                        string modal = await view.ExecuteScriptAsync("(()=>{document.getElementById('scheduleBtn').click();return document.getElementById('chinaCalendar').checked&&document.getElementById('todayMode').value==='0'&&document.querySelector('.modal').getBoundingClientRect().bottom<=innerHeight;})()");
                        if (modal != "true") throw new Exception("schedule modal layout/values: " + modal);
                        using (var output = File.Create(Path.Combine(temp, "calendar-settings.png")))
                            await view.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, output);
                        string edits = await view.ExecuteScriptAsync("(()=>{document.getElementById('todayMode').value='1';window.setAppState(" + state + ");return document.getElementById('todayMode').value==='1';})()");
                        if (edits != "true") throw new Exception("live refresh overwrites pending edits");
                        Console.WriteLine("PASS: calendar main panel, settings layout, defaults, editing stability. " + temp);
                        result = 0;
                    }
                    catch (Exception ex) { Console.Error.WriteLine(ex); }
                    finally { form.Close(); }
                };
                string html = (string)typeof(MainForm).GetMethod("BuildMainHtml", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, null);
                view.NavigateToString(html);
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); form.Close(); }
        };
        timeout.Start();
        Application.Run(form);
        timeout.Dispose();
        form.Dispose();
        return result;
    }
}
