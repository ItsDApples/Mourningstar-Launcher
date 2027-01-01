**English** | [简体中文](docs/zh-CN/THIRD_PARTY_LICENSES.md)

# Third-Party Component Licenses (THIRD_PARTY_LICENSES)

The main application (Mourningstar Launcher) is released under the [PolyForm Noncommercial License 1.0.0](LICENSE)
(noncommercial use, modification and distribution are permitted; **commercial use is prohibited** and requires separate written permission).

The following bundled components come from third-party open-source projects and are distributed under their own license terms.
**These components are not restricted by this project's noncommercial terms** — you may use them separately under their upstream licenses.

| Component | Location | Upstream Project | License |
| --- | --- | --- | --- |
| Darktide Mod Framework (loader + mods/base + mods/dmf) | `dmf_payload/mods/` | [Darktide-Mod-Framework/Darktide-Mod-Framework](https://github.com/Darktide-Mod-Framework/Darktide-Mod-Framework) | MIT |
| dtkit-patch (patching tool) | `dmf_payload/tools/dtkit-patch.exe` | [ManShanko/dtkit-patch](https://github.com/ManShanko/dtkit-patch) | MIT OR Apache-2.0 (redistributed here under MIT) |
| SortableJS (frontend drag sorting) | `static/vendor/sortablejs/Sortable.min.js` | [SortableJS/Sortable](https://github.com/SortableJS/Sortable) | MIT |
| dt-mod-autopatch (autoload plugin) | `dmf_payload/binaries/plugins/_dt_mod_autopatch.dll` | [ManShanko/dt-mod-autopatch](https://github.com/ManShanko/dt-mod-autopatch) | MIT |

> Note: [xsSplater/Darktide_laucher_bypass](https://github.com/xsSplater/Darktide_laucher_bypass) (GPL-3.0) is mentioned for reference/acknowledgement only and **is not distributed with this software**, so this software does not assume GPL distribution obligations.

## Component Copyright Notices

- Darktide Mod Framework: Copyright (c) 2018 Vermintide Mod Framework
- dtkit-patch: Copyright (c) 2022 manshanko (also available under Apache-2.0; see upstream LICENSE-APACHE)
- dt-mod-autopatch: Copyright (c) 2025 manshanko
- SortableJS: Copyright (c) 2013-2020 All contributors to Sortable

## MIT License (applies to all MIT components above)

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
