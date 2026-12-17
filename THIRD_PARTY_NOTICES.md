# Third-party components in Lethen 0.16.0
- Lucide Icons 1.89.0 — ISC, with MIT notices for Feather-derived icons.
  Selected SVG outlines are converted to WPF geometry. License: licenses/Lucide-LICENSE.txt.
  Source: https://github.com/lucide-icons/lucide/tree/1.89.0
- GitHub Invertocat for the repository link — GitHub's Octicons, MIT. GitHub marks are trademarks of GitHub, Inc.
  License: licenses/Octicons-MIT.txt. Source: https://github.com/primer/octicons/blob/main/icons/mark-github-16.svg
- Microsoft.Data.Sqlite and Microsoft.Data.Sqlite.Core 10.0.14 — MIT.
  Package metadata: © Microsoft Corporation. All rights reserved.
  License: licenses/Microsoft.Data.Sqlite-MIT.txt; upstream https://github.com/dotnet/efcore/blob/main/LICENSE.txt
- SQLitePCLRaw bundle/core/provider/lib.e_sqlite3 2.1.13 — Apache-2.0.
  Package metadata: Copyright 2014-2024 SourceGear, LLC.
  License: licenses/SQLitePCLRaw-Apache-2.0.txt; upstream https://github.com/ericsink/SQLitePCL.raw/blob/master/LICENSE.TXT
- The native SQLite engine is public domain: https://www.sqlite.org/copyright.html
- The portable build includes Microsoft .NET / Windows Desktop runtime 10.0.15.
  Their original license/notices files are copied from the installed runtime packages into licenses/.
Package versions and license expressions were checked against installed NuGet metadata.
SQLite provider license texts were retrieved from official upstream default branches on 2026-11-02;
the public version tag URLs were unavailable. Runtime license files are from the actual 10.0.15 packages.
These notices do not assign a license or copyright holder to Lethen itself.
Additional local assets in0.12.0:
- Microsoft Fluent Emoji, MIT, Copyright (c) Microsoft Corporation.
  Source: https://github.com/microsoft/fluentui-emoji at1ffb34c752ecf5d402f04cfb4b392c77f57c54bc.
  License: licenses/Fluent-Emoji-MIT.txt.1594 primary 3D emoji PNGs resampled to64px; one upstream duplicate glyph omitted. Exact source paths and original SHA256 hashes: src/Lethen.App/Assets/Emoji/sources.json.
- Unicode CLDR Russian annotations, Unicode-3.0 (data), Copyright Unicode, Inc.
  Source: https://github.com/unicode-org/cldr at0c0d98c9d1fd2efaa2cb191a6bf2626d9d1e288b, common/annotations/ru.xml and common/annotationsDerived/ru.xml.
  License and complete notice: licenses/Unicode-CLDR.txt. Only annotation data, not LDML specification text, is incorporated.
- Microsoft Fluent UI System Icons, MIT, Copyright (c) Microsoft Corporation.
  Source: https://github.com/microsoft/fluentui-system-icons at9eb184e96268d3293462f9d9d19225b4c7b07774.
  License: licenses/Fluent-System-Icons-MIT.txt. Official16px and20px regular/filled SVG paths embedded as WPF geometry. Provenance: licenses/Fluent-System-Icons.sources.json.
The490 special-symbol records have project-authored RU/EN descriptions. No font file, code package or network client was added for these assets. Emoji and symbol modules operate entirely offline.
Voice input in 0.14.0 (optional module, explicit download)
- Whisper.net 1.9.1, MIT, Copyright (c) 2024 sandrohanea.
  Source commit 98278acc38ae23590cdfa9859f78f089abae52a7.
  License licenses/Whisper.net-MIT.txt. https://github.com/sandrohanea/whisper.net
- Microsoft.Extensions.AI.Abstractions 10.2.0, MIT, Microsoft Corporation.
  Transitive managed dependency of Whisper.net, used only as an API abstraction.
  MIT text licenses/Microsoft.Data.Sqlite-MIT.txt. https://github.com/dotnet/extensions
- Optional Whisper.net.Runtime 1.9.1 CPU DLLs, MIT; whisper.cpp submodule
  f24588a272ae8e23280d9c220536437164e6ed28. License licenses/whisper.cpp-MIT.txt.
  Pinned NuGet package SHA256 B5224F0DAD44D5EB8233E5D83F4333A8A3FCCADC77095F50F361F06D65E0736B.
- Optional multilingual Whisper base model, MIT, OpenAI.
  License licenses/Whisper-model-MIT.txt. Model distribution ggerganov/whisper.cpp
  at Hugging Face revision 5359861c739e955e79d9a303bcbc70fb988958b1.
  SHA256 60ED5BC3DD14EEA856493D334349B405782DDCAF0028D4B5DF4088345FBA2EFE.
Voice runtime/model downloads contact NuGet and Hugging Face only after an explicit
settings action. Recognition is local. No audio upload or application telemetry.
Voice input in 0.15.0 (optional GigaAM module)
- sherpa-onnx managed wrapper 1.13.8, Apache-2.0, Next-gen Kaldi development team; source dc5583f49917e4c95f6e7d862bb378e4ed5e9076. PackageDownload is used for the managed build reference only; native platform packages are not pulled into the portable app. License licenses/sherpa-onnx-Apache-2.0.txt. https://github.com/k2-fsa/sherpa-onnx/tree/v1.13.8
- Optional GigaAM v3 E2E CTC INT8 Russian weights and tokens, MIT, Copyright (c) 2024 GigaChat Team. License licenses/GigaAM-MIT.txt. ONNX export https://huggingface.co/csukuangfj/sherpa-onnx-nemo-ctc-punct-giga-am-v3-russian-2025-12-16 at revision 4fb5407ff028a69fec516cdf4c10fac9ddea7c16. Model SHA256 D5FEA8DF94263C285E54B21E5774B707C707192D3BDBEFFD7B1EB07FB6743B35; tokens SHA256 142DE7570B3DE5B3035CE111A89C228E80E6085273731D944093DDF24FA539CD. Original project https://github.com/salute-developers/GigaAM.
Licenses and ONNX notices are embedded in the application and copied into the selected module on installation. No voice model/native engine is bundled in the base portable EXE. Both voice engines remain off unless explicitly enabled.
Lethen 0.15.3 uses the published ASR-only sherpa runtime asset voice-runtime-1.13.8-asr1 from DmitryHorizon/Lethen. The earlier GPL/TTS-containing NuGet runtime is no longer the GigaAM download target. Runtime ZIP SHA256 A0F71BD93596A0BFAB1CCDFC2445CDC406D97F13D6052AD221B790F34FB77F98. Dependency notices are extracted into the module licenses directory. Exact source and dependency references are in the runtime ZIP README. Older module folders are preserved on upgrade.

Optional screen text extraction (0.18.11)
- Tesseract 5.5.4, Apache-2.0: https://github.com/tesseract-ocr/tesseract/tree/5.5.4
- Leptonica 1.87.0, BSD-2-Clause: https://github.com/DanBloomberg/leptonica/tree/1.87.0
  Native Windows x64 DLLs are extracted from TesseractOCR 5.5.5:
  https://www.nuget.org/packages/TesseractOCR/5.5.5
  Package SHA256 89EF984A31136B591B0D370788BA8F91A743537AD7C2A8D46B817A8E11D540B2.
  The managed wrapper and command-line executable are not used or distributed.
- Russian and English tessdata_fast models, Apache-2.0:
  https://github.com/tesseract-ocr/tessdata_fast/tree/87416418657359cb625c412a48b6e1d6d41c29bd
The optional module is downloaded only on a settings action. Engine and model
license texts and pinned sources are saved beside it. No OCR binaries or models
are bundled in the base portable app. Screen recognition is local; selected
image pixels are processed in memory, with no screenshot file or image upload.
Recognized text is copied, inserted or saved to history only on an explicit action.

Screenshot panning cursor (0.18.13)
- Unmodified grabbing.cur from Grab-to-pan.js, Copyright 2013-2015 Rob Wu,
  Apache-2.0. Only the cursor artwork is included, not the JavaScript library.
  Source: https://github.com/Rob--W/grab-to-pan.js/blob/master/grabbing.cur
  Attribution and asset SHA256: licenses/Grab-Cursor-NOTICE.txt.
  Full Apache-2.0 text: licenses/SQLitePCLRaw-Apache-2.0.txt.
