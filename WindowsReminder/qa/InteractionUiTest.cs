using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

internal static class InteractionUiTest
{
    private static async System.Threading.Tasks.Task Check(WebView2 view, string label, string expression)
    {
        string actual = await view.ExecuteScriptAsync(expression);
        if (actual != "true") throw new Exception(label + ": " + actual);
        Console.WriteLine("PASS: " + label);
    }

    private static async System.Threading.Tasks.Task Key(WebView2 view, string key, string code, int virtualKey)
    {
        string payload = "\"key\":\"" + key + "\",\"code\":\"" + code + "\",\"windowsVirtualKeyCode\":" + virtualKey;
        await view.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent", "{\"type\":\"keyDown\"," + payload + "}");
        await view.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent", "{\"type\":\"keyUp\"," + payload + "}");
    }

    [STAThread]
    public static int Main()
    {
        Application.EnableVisualStyles();
        int result = 1;
        string temp = Path.Combine(Path.GetTempPath(), "lumbar-interaction-ui-" + Guid.NewGuid().ToString("N"));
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
                        await System.Threading.Tasks.Task.Delay(260);
                        await Check(view, "dialog focus and background isolation", "document.querySelector('.content').inert && document.activeElement.id==='chinaCalendar' && !document.getElementById('scheduleModal').inert");
                        await Check(view, "focus returns after Escape", "(()=>{document.activeElement.dispatchEvent(new KeyboardEvent('keydown',{key:'Escape',bubbles:true}));return document.getElementById('scheduleModal').inert && !document.querySelector('.content').inert && document.activeElement.id==='scheduleBtn';})()");
                        await Check(view, "keyboard opens without animation", "(()=>{openSchedule();return getComputedStyle(document.querySelector('.modal')).transitionDuration==='0s';})()");
                        await Check(view, "keyboard dropdown choice and Escape nesting", "(()=>{const trigger=document.getElementById('todayTrigger');trigger.focus();trigger.dispatchEvent(new KeyboardEvent('keydown',{key:'ArrowDown',bubbles:true}));trigger.dispatchEvent(new KeyboardEvent('keydown',{key:'End',bubbles:true}));trigger.dispatchEvent(new KeyboardEvent('keydown',{key:'Enter',bubbles:true}));if(document.getElementById('todayMode').value!=='2'||trigger.getAttribute('aria-expanded')!=='false')return false;trigger.click();trigger.dispatchEvent(new KeyboardEvent('keydown',{key:'Escape',bubbles:true}));return !document.getElementById('scheduleModal').inert&&trigger.getAttribute('aria-expanded')==='false';})()");
                        await Check(view, "Tab boundaries", "(()=>{const first=document.getElementById('chinaCalendar'),last=document.getElementById('saveSchedule');last.focus();last.dispatchEvent(new KeyboardEvent('keydown',{key:'Tab',bubbles:true,cancelable:true}));if(document.activeElement!==first)return false;first.dispatchEvent(new KeyboardEvent('keydown',{key:'Tab',shiftKey:true,bubbles:true,cancelable:true}));return document.activeElement===last;})()");
                        await view.ExecuteScriptAsync("document.getElementById('todayTrigger').focus()");
                        await Key(view, " ", "Space", 32);
                        await Check(view, "real Space opens combobox", "document.getElementById('todayTrigger').getAttribute('aria-expanded')==='true'");
                        await Key(view, "ArrowDown", "ArrowDown", 40);
                        await Key(view, "Enter", "Enter", 13);
                        await Check(view, "real Enter selects without reopening", "document.getElementById('todayTrigger').getAttribute('aria-expanded')==='false'&&document.getElementById('todayMode').value==='0'");
                        await view.ExecuteScriptAsync("document.getElementById('saveSchedule').focus()");
                        await Key(view, "Tab", "Tab", 9);
                        await Check(view, "real Tab stays within dialog", "document.activeElement.id==='chinaCalendar'");
                        await view.ExecuteScriptAsync("document.querySelector('.day input').focus();window.dayWasChecked=document.activeElement.checked");
                        await Key(view, " ", "Space", 32);
                        await Check(view, "real Space toggles weekday", "document.activeElement.checked!==window.dayWasChecked&&document.activeElement.parentElement.classList.contains('active')===document.activeElement.checked");
                        await Check(view, "checkbox keyboard access and pressed state", "Array.from(document.querySelectorAll('.day input')).every(x=>getComputedStyle(x).display!=='none'&&x.getAttribute('aria-label'))&&document.querySelector('#sitSegs button.active').getAttribute('aria-pressed')==='true'");
                        await Check(view, "pointer motion and rapid reversal", "(()=>{document.dispatchEvent(new PointerEvent('pointerdown',{bubbles:true}));closeSchedule();openSchedule();return !document.getElementById('scheduleModal').inert&&getComputedStyle(document.querySelector('.modal')).transitionDuration==='0.22s';})()");
                        await System.Threading.Tasks.Task.Delay(260);
                        await Check(view, "dropdown pointer selection", "(()=>{document.getElementById('todayTrigger').click();document.getElementById('todayOption1').click();return document.getElementById('todayMode').value==='1'&&document.getElementById('todayValue').textContent==='今天上班';})()");
                        await Check(view, "save bridge payload", "(()=>{window.uiMessages=[];chrome.webview.postMessage=o=>window.uiMessages.push(o);document.getElementById('saveSchedule').click();return window.uiMessages.length===3&&window.uiMessages[1].action==='calendarOptions'&&window.uiMessages[1].today===1&&document.getElementById('scheduleModal').inert;})()");
                        await view.CoreWebView2.CallDevToolsProtocolMethodAsync("Emulation.setEmulatedMedia", "{\"features\":[{\"name\":\"prefers-reduced-motion\",\"value\":\"reduce\"}]}");
                        await Check(view, "reduced motion", "(()=>{openSchedule();closeSchedule();return getComputedStyle(document.querySelector('.modal')).transform==='none'&&getComputedStyle(document.querySelector('.modal')).transitionDuration==='0s';})()");
                        await view.CoreWebView2.CallDevToolsProtocolMethodAsync("Emulation.setEmulatedMedia", "{\"features\":[]}");
                        await Check(view, "single accent hierarchy", "document.body.dataset.overdue==='false'&&getComputedStyle(document.getElementById('phaseBtn')).backgroundColor==='rgb(230, 244, 241)'");
                        await view.ExecuteScriptAsync("window.setAppState(Object.assign(" + state + ", {overdue:true}))");
                        await Check(view, "due action is emphasized", "document.body.dataset.overdue==='true'&&getComputedStyle(document.getElementById('phaseBtn')).backgroundColor==='rgb(201, 64, 53)'");
                        await view.ExecuteScriptAsync("window.setAppState(" + state + ");document.dispatchEvent(new PointerEvent('pointerdown',{bubbles:true}));active('sitSegs',60)");
                        await System.Threading.Tasks.Task.Delay(65);
                        await Check(view, "selection indicator moves between positions", "(()=>{const g=document.getElementById('sitSegs'),x=new DOMMatrix(getComputedStyle(g,':before').transform).m41,w=parseFloat(getComputedStyle(g,':before').width);return x>2*w&&x<4*w;})()");
                        await view.ExecuteScriptAsync("active('sitSegs',20)");
                        await System.Threading.Tasks.Task.Delay(270);
                        await Check(view, "interrupted selection settles on latest target", "(()=>{const g=document.getElementById('sitSegs');return Math.abs(new DOMMatrix(getComputedStyle(g,':before').transform).m41-parseFloat(getComputedStyle(g,':before').width))<1;})()");
                        await view.ExecuteScriptAsync("window.setAppState(" + state + ")");
                        await view.CoreWebView2.CallDevToolsProtocolMethodAsync("Emulation.setEmulatedMedia", "{\"features\":[{\"name\":\"prefers-reduced-transparency\",\"value\":\"reduce\"}]}");
                        await Check(view, "reduced transparency uses solid material", "getComputedStyle(document.querySelector('.modal')).backdropFilter==='none'&&getComputedStyle(document.querySelector('.modal')).backgroundColor==='rgb(247, 248, 250)'");
                        await view.CoreWebView2.CallDevToolsProtocolMethodAsync("Emulation.setEmulatedMedia", "{\"features\":[{\"name\":\"prefers-contrast\",\"value\":\"more\"}]}");
                        await Check(view, "increased contrast separates surfaces", "getComputedStyle(document.querySelector('.modal')).backdropFilter==='none'&&getComputedStyle(document.querySelector('.modal')).borderTopColor==='rgb(84, 91, 97)'");
                        await view.CoreWebView2.CallDevToolsProtocolMethodAsync("Emulation.setEmulatedMedia", "{\"features\":[]}");
                        view.ZoomFactor = 1.5;
                        await System.Threading.Tasks.Task.Delay(100);
                        await Check(view, "150 percent zoom keeps settings reachable", "(()=>{openSchedule();const m=document.querySelector('.modal');m.scrollTop=m.scrollHeight;return m.getBoundingClientRect().bottom<=innerHeight&&document.getElementById('saveSchedule').getBoundingClientRect().bottom<=innerHeight;})()");
                        view.ZoomFactor = 1;
                        await System.Threading.Tasks.Task.Delay(100);
                        form.ClientSize = new Size(360, 560);
                        await Check(view, "short viewport modal remains scrollable", "(()=>{openSchedule();const m=document.querySelector('.modal');return m.getBoundingClientRect().bottom<=innerHeight&&getComputedStyle(m).overflowY==='auto';})()");
                        form.ClientSize = new Size(426, 790);
                        await view.ExecuteScriptAsync("closeSchedule();document.querySelector('.modal').scrollTop=0");
                        await System.Threading.Tasks.Task.Delay(200);
                        await Check(view, "normal viewport has no unnecessary scrollbar", "document.body.scrollHeight<=document.body.clientHeight");
                        using (var output = File.Create(Path.Combine(temp, "interaction-main.png")))
                            await view.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, output);
                        await Check(view, "visual review menu open", "(()=>{openSchedule();document.getElementById('todayTrigger').click();return true;})()");
                        await System.Threading.Tasks.Task.Delay(260);
                        using (var output = File.Create(Path.Combine(temp, "interaction-settings.png")))
                            await view.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, output);
                        Console.WriteLine("PASS: interaction, focus, dropdown, bridge, reduced motion, and viewport checks. " + temp);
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
