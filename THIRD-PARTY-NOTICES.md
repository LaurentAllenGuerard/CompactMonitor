# Third-party notices

CompactPerf is MIT licensed (see [LICENSE](LICENSE)). A published build bundles the components below, each under
a permissive license whose text follows. The native Skia and HarfBuzz libraries inside SkiaSharp and HarfBuzzSharp
carry further notices of their own, reproduced verbatim in
[third-party/SkiaSharp-THIRD-PARTY-NOTICES.txt](third-party/SkiaSharp-THIRD-PARTY-NOTICES.txt). A self-contained
build also ships the .NET runtime (MIT, .NET Foundation and Contributors), whose own THIRD-PARTY-NOTICES.TXT the
publish script copies next to the binary.

| Component | Version | License | Copyright |
|---|---|---|---|
| Avalonia (Avalonia, Avalonia.Desktop, Avalonia.Themes.Fluent, Avalonia.Skia, Avalonia.Win32, Avalonia.X11, Avalonia.FreeDesktop, Avalonia.Native, Avalonia.Controls.ColorPicker, Avalonia.Remote.Protocol, Avalonia.Themes.Simple) | 11.3.22 | MIT | Copyright 2013-2026 © The AvaloniaUI Project |
| Avalonia.Angle.Windows.Natives (ANGLE) | 2.1.25547.20250602 | BSD-3-Clause | Copyright 2018 The ANGLE Project Authors |
| SkiaSharp and SkiaSharp.NativeAssets.* | 2.88.9 | MIT | Copyright (c) 2015-2016 Xamarin, Inc.; Copyright (c) 2017-2018 Microsoft Corporation |
| Skia (inside libSkiaSharp) | bundled with SkiaSharp 2.88.9 | BSD-3-Clause | Copyright (c) 2011 Google Inc. (text in the SkiaSharp notices) |
| HarfBuzzSharp and HarfBuzzSharp.NativeAssets.* | 8.3.1.1 | MIT | Copyright (c) 2015-2016 Xamarin, Inc.; Copyright (c) 2017-2018 Microsoft Corporation |
| HarfBuzz (inside libHarfBuzzSharp) | bundled with HarfBuzzSharp 8.3.1.1 | MIT (Old MIT) | HarfBuzz contributors (text in the SkiaSharp notices) |
| MicroCom.Runtime | 0.11.0 | MIT | Copyright 2021 © Nikita Tsukanov |
| Tmds.DBus.Protocol (Linux builds) | 0.21.3 | MIT | Copyright Tom Deseyn |
| System.Management, System.CodeDom | 10.0.14 | MIT | Copyright (c) .NET Foundation and Contributors |

The widget also calls libraries that are part of the operating system or its drivers and are not redistributed:
PDH, D3DKMT, WLAN and DWM on Windows, NVML from the NVIDIA driver, `/proc` and `/sys` on Linux. The Segoe UI
fonts are used from the Windows installation and are not bundled.

## MIT License

Applies to Avalonia, SkiaSharp, HarfBuzzSharp, MicroCom.Runtime, Tmds.DBus.Protocol, System.Management,
System.CodeDom and the .NET runtime, each with the copyright line given in the table above.

Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated
documentation files (the "Software"), to deal in the Software without restriction, including without limitation
the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and
to permit persons to whom the Software is furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all copies or substantial portions of
the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO
THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF
CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS
IN THE SOFTWARE.

## BSD 3-Clause License (ANGLE)

Copyright 2018 The ANGLE Project Authors.
All rights reserved.

Redistribution and use in source and binary forms, with or without modification, are permitted provided that the
following conditions are met:

Redistributions of source code must retain the above copyright notice, this list of conditions and the following
disclaimer.

Redistributions in binary form must reproduce the above copyright notice, this list of conditions and the
following disclaimer in the documentation and/or other materials provided with the distribution.

Neither the name of TransGaming Inc., Google Inc., 3DLabs Inc. Ltd., nor the names of their contributors may be
used to endorse or promote products derived from this software without specific prior written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS" AND ANY EXPRESS OR IMPLIED
WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR
PURPOSE ARE DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT OWNER OR CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT,
INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF
SUBSTITUTE GOODS OR SERVICES; LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY
THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING
IN ANY WAY OUT OF THE USE OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.

## Skia and HarfBuzz

The BSD 3-Clause license of Skia (Google Inc.), the license of HarfBuzz and the notices of everything else
compiled into libSkiaSharp and libHarfBuzzSharp are in
[third-party/SkiaSharp-THIRD-PARTY-NOTICES.txt](third-party/SkiaSharp-THIRD-PARTY-NOTICES.txt), copied unchanged
from the SkiaSharp 2.88.9 package.
