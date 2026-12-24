using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

internal static class OfficeRhythmUiTest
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
                        string state = "{running:true,overdue:false,phase:'sitting',status:'距离起身还有',sub:'久坐中',caption:'到点后会自动提醒',time:'29:59',toggleText:'暂停计时',phaseText:'我站起来了',sitting:30,standing:10,progress:.1,scheduleActive:true,workStart:540,workEnd:1110,workDays:62,chinaCalendar:true,todayOverride:0,calendarInfo:'工作日',calendarSync:'已同步',lunchEnabled:true,lunchStart:720,lunchEnd:810,awayThreshold:5,hasAvailability:true,hasFullscreen:true,autoFullscreen:true}";
                        string checks = await view.ExecuteScriptAsync("(()=>{window.setAppState(" + state + ");openSchedule();return document.getElementById('lunchEnabled').checked&&document.getElementById('lunchStart').value==='12:00'&&document.getElementById('lunchEnd').value==='13:30'&&!document.getElementById('availabilityOptions').hidden&&document.getElementById('awayThreshold').value==='5'&&!document.getElementById('fullscreenOptions').hidden&&document.getElementById('autoFullscreen').checked;})()");
                        if (checks != "true") throw new Exception("new settings not bound: " + checks);
                        string edit = await view.ExecuteScriptAsync("(()=>{document.getElementById('lunchStart').value='12:15';window.setAppState(" + state + ");return document.getElementById('lunchStart').value==='12:15';})()");
                        if (edit != "true") throw new Exception("timer overwrote unsaved lunch edit");
                        string invalid = await view.ExecuteScriptAsync("(()=>{window.messages=[];chrome.webview.postMessage=o=>window.messages.push(o);document.getElementById('lunchEnd').value='11:00';document.getElementById('saveSchedule').click();return messages.length===0&&!document.getElementById('scheduleModal').inert&&!!document.getElementById('scheduleError').textContent;})()");
                        if (invalid != "true") throw new Exception("invalid interval must keep dialog open without saving");
                        string saved = await view.ExecuteScriptAsync("(()=>{document.getElementById('lunchEnd').value='13:45';document.getElementById('awayThreshold').value=10;document.getElementById('saveSchedule').click();let m=messages[0];return messages.length===3&&m.action==='setSchedule'&&m.lunchEnabled===1&&m.lunchStart===735&&m.lunchEnd===825&&m.awayThreshold===10&&m.autoFullscreen===1;})()");
                        if (saved != "true") throw new Exception("new settings bridge payload failed");
                        await view.ExecuteScriptAsync("openSchedule();document.getElementById('awayThreshold').scrollIntoView({block:'center'})");
                        using (var output = File.Create(Path.Combine(temp, "office-rhythm-settings.png")))
                            await view.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, output);
                        string detached = await view.ExecuteScriptAsync("(()=>{closeSchedule();const s=" + state + ";s.hasAvailability=false;s.hasFullscreen=false;window.setAppState(s);openSchedule();return document.getElementById('availabilityOptions').hidden&&getComputedStyle(document.getElementById('fullscreenOptions')).display==='none'&&!document.getElementById('lunchEnabled').disabled;})()");
                        if (detached != "true") throw new Exception("detached module leaks desktop settings or disables lunch");
                        string disabled = await view.ExecuteScriptAsync("(()=>{document.getElementById('lunchEnabled').click();return document.getElementById('lunchStart').disabled&&document.getElementById('lunchEnd').disabled;})()");
                        if (disabled != "true") throw new Exception("disabled lunch fields still editable");
                        Console.WriteLine("PASS: office rhythm UI defaults, edit persistence, validation, save payload, optional module visibility. " + temp);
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
