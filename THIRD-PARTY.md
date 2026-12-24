# Third-party software

## ZX0

Levels, sprites and the engine are packed with [ZX0](https://github.com/einar-saukas/ZX0) by Einar Saukas.

- `src/Studio.Core/Build/Zx0.cs` is a C# port of its compressor.
- `engine/zx0.asm` is its "Standard" decompressor, by Einar Saukas and Urusergi. It is part of every game the studio builds.
  Its author asks one thing of anyone who uses it, including commercially: **say in your game's documentation that it uses ZX0.**

The compressor's licence:

```text
BSD 3-Clause License

Copyright (c) 2021, Einar Saukas
All rights reserved.

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions are met:

1. Redistributions of source code must retain the above copyright notice, this
   list of conditions and the following disclaimer.

2. Redistributions in binary form must reproduce the above copyright notice,
   this list of conditions and the following disclaimer in the documentation
   and/or other materials provided with the distribution.

3. Neither the name of the copyright holder nor the names of its
   contributors may be used to endorse or promote products derived from
   this software without specific prior written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS"
AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE
IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE
DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT HOLDER OR CONTRIBUTORS BE LIABLE
FOR ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL
DAMAGES (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR
SERVICES; LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER
CAUSED AND ON ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY,
OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE
OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
```

## Not in this repository

The Windows and macOS packages have the notices for what they contain in their `licences` folders.

| What | Used for | Licence |
|---|---|---|
| [Avalonia](https://github.com/AvaloniaUI/Avalonia) | The editor's window. Packaged with the app, along with SkiaSharp, HarfBuzzSharp, ANGLE (on Windows), the Inter font and .NET | MIT, and others |
| [sjasmplus](https://github.com/z00m128/sjasmplus) | Assembles each game. Packaged with the Windows and macOS apps, along with the Lua and LuaBridge it includes | BSD-3-Clause, MIT |
| [SkoolKit](https://github.com/skoolkid/skoolkit) | Simulated Spectrums for the checks. Not needed to make games | GPL-3.0 |
