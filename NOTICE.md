# Third-party notices

Multiball Launcher is licensed under the MIT License (`LICENSE`). The Windows download also contains the software
listed here. Each part stays under its own licence.

An installed copy and the portable zip have Multiball Launcher's licence as `LICENSE.txt` and this file as
`THIRD-PARTY-NOTICES.txt`, both next to `multiball.exe`. There, this file is followed by the notice files that the
parts below carry for the software built into them, copied unchanged from the packages of that build.

## In the Windows download

The .NET runtime:

- .NET 10 runtime, ASP.NET Core and Windows Forms (Microsoft.NETCore.App, Microsoft.AspNetCore.App and
  Microsoft.WindowsDesktop.App, built into the download so that no .NET install is needed) - MIT License -
  Copyright (c) .NET Foundation and Contributors - https://github.com/dotnet/dotnet
- System.Management 11.0.1 and System.CodeDom 11.0.1 - MIT License - Copyright (c) .NET Foundation and Contributors -
  read the PC's details for the health page and problem reports.
- System.Drawing.Common 6.0.0 and Microsoft.Win32.SystemEvents 6.0.0 - MIT License - Copyright (c) .NET Foundation
  and Contributors - asked for by QRCoder; the files in the download are the newer ones of Windows Forms above.

Drawing and input:

- SkiaSharp 4.159.0 and SkiaSharp.NativeAssets.Win32 4.159.0 - MIT License - Copyright (c) 2015-2016 Xamarin, Inc.,
  Copyright (c) 2017-2018 Microsoft Corporation - https://github.com/mono/SkiaSharp - draws the wheel, the
  backglass and the DMD. `libSkiaSharp.dll` contains Skia and the libraries Skia uses (FreeType, libpng,
  libjpeg-turbo, libwebp, zlib, expat and others); their notices are SkiaSharp's own notice file, which follows in
  `THIRD-PARTY-NOTICES.txt`.
- ppy.SDL3-CS 2026.1002.1 - MIT License - Copyright (c) 2024 ppy Pty Ltd - https://github.com/ppy/SDL3-CS -
  windows, keyboard and gamepads.
- SDL 3 (`SDL3.dll`, from the ppy.SDL3-CS package) - zlib License - Copyright (C) 1997-2026 Sam Lantinga
  <slouken@libsdl.org> - https://github.com/libsdl-org/SDL
- Vortice.Direct3D11 3.9.0, Vortice.DXGI 3.9.0 and Vortice.DirectX 3.9.0 - MIT License - Copyright (c) Amer Koleci
  and Contributors - https://github.com/amerkoleci/Vortice.Windows - takes the table pictures on HDR screens.
- Vortice.Mathematics 2.1.0 - MIT License - Copyright (c) Amer Koleci and contributors -
  https://github.com/amerkoleci/Vortice.Mathematics
- SharpGen.Runtime 2.4.2-beta and SharpGen.Runtime.COM 2.4.2-beta - MIT License - (c) 2010-2017 Alexandre Mutel,
  2017-2023 Jeremy Koritzinsky, 2023-2024 Amer Koleci - https://github.com/SharpGenTools/SharpGenTools - used by
  the Vortice libraries.

Other:

- QRCoder 1.9.0 - MIT License - Copyright (c) 2013-2025 Raffael Herrmann, Copyright (c) 2024-2025 Shane Krueger -
  https://github.com/Shane32/QRCoder - the QR code of the companion's address.

Not in the download: SkiaSharp.NativeAssets.macOS 4.159.0 (MIT License) comes with SkiaSharp and has no files in a
Windows build.

## The setup program

`MultiballLauncherSetup.exe` is made with Inno Setup 7 (https://jrsoftware.org/isinfo.php), under the Inno Setup
License (https://jrsoftware.org/files/is/license.txt). Copyright (C) 1997-2026 Jordan Russell. All rights reserved.
Portions Copyright (C) 2000-2026 Martijn Laan. All rights reserved.

## The Discord bot

The bot (`src/Multiball.Bot`) is a separate container image and not part of the Windows download.

- BouncyCastle.Cryptography 2.4.0 - MIT License - Copyright (c) 2000-2024 The Legion of the Bouncy Castle Inc.
  (https://www.bouncycastle.org) - checks Discord's signature on every request.
- The image is built on Microsoft's ASP.NET Core runtime image (`mcr.microsoft.com/dotnet/aspnet`), which carries the
  licence and notices of the .NET runtime inside it.

## Licence texts

### MIT License

For each part above marked "MIT License", with the copyright lines given there:

Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated
documentation files (the "Software"), to deal in the Software without restriction, including without limitation the
rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to
permit persons to whom the Software is furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all copies or substantial portions of the
Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE
WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR
COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR
OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.

### zlib License (SDL)

Copyright (C) 1997-2026 Sam Lantinga <slouken@libsdl.org>

This software is provided 'as-is', without any express or implied warranty. In no event will the authors be held
liable for any damages arising from the use of this software.

Permission is granted to anyone to use this software for any purpose, including commercial applications, and to
alter it and redistribute it freely, subject to the following restrictions:

1. The origin of this software must not be misrepresented; you must not claim that you wrote the original software.
   If you use this software in a product, an acknowledgment in the product documentation would be appreciated but is
   not required.
2. Altered source versions must be plainly marked as such, and must not be misrepresented as being the original
   software.
3. This notice may not be removed or altered from any source distribution.
