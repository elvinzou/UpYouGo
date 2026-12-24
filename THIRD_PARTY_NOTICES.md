# Third-Party Notices

UpYouGo for Windows includes the following third-party binary components under `WindowsReminder/` to support building and running the WebView2 main panel without external NuGet restore:

## Microsoft Edge WebView2 SDK (`1.0.4078.44`)

- `Microsoft.Web.WebView2.Core.dll`
- `Microsoft.Web.WebView2.WinForms.dll`
- `WebView2Loader.dll`

Copyright (C) Microsoft Corporation. All rights reserved.

These files are redistributed unmodified from the official Microsoft Edge WebView2 SDK NuGet package (`Microsoft.Web.WebView2`). Use and redistribution of Microsoft Edge WebView2 components are governed by Microsoft's WebView2 redistribution license terms:
- https://www.nuget.org/packages/Microsoft.Web.WebView2
- https://developer.microsoft.com/microsoft-edge/webview2/

The **WebView2 Runtime** itself is **not** bundled in this repository or in `UpYouGo-Setup.exe`.

## .NET Framework

UpYouGo compiles against and runs on the Windows .NET Framework (4.8 recommended) using `csc.exe` shipped with Windows. No .NET Framework binaries are redistributed in this repository.
