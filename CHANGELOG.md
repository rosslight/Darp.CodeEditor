# Changelog

## [0.10.2](https://github.com/rosslight/Darp.CodeEditor/compare/v0.10.1...v0.10.2) (2026-12-29)


### Bug Fixes

* complete members after a dot above an awaited call ([#117](https://github.com/rosslight/Darp.CodeEditor/issues/117)) ([b14f168](https://github.com/rosslight/Darp.CodeEditor/commit/b14f168089c93bca140c459ac415f43a683ed667))

## [0.10.1](https://github.com/rosslight/Darp.CodeEditor/compare/v0.10.0...v0.10.1) (2026-12-27)


### Bug Fixes

* draw the caret between the characters ([#115](https://github.com/rosslight/Darp.CodeEditor/issues/115)) ([c580d42](https://github.com/rosslight/Darp.CodeEditor/commit/c580d4250a151d7fbc03eccb1ede9b4a0a148cd3))

## [0.10.0](https://github.com/rosslight/Darp.CodeEditor/compare/v0.9.2...v0.10.0) (2026-12-22)


### Features

* stream IAsyncEnumerable results across the script bridge ([#113](https://github.com/rosslight/Darp.CodeEditor/issues/113)) ([f07c0f6](https://github.com/rosslight/Darp.CodeEditor/commit/f07c0f6734e7e09d13fdff23ebcdf708a918ee5c))


### Bug Fixes

* rebuild only the lines whose colors change ([#112](https://github.com/rosslight/Darp.CodeEditor/issues/112)) ([164bc0c](https://github.com/rosslight/Darp.CodeEditor/commit/164bc0cac5854b3f5ae8914f4e3451ba693ffc0d))

## [0.9.2](https://github.com/rosslight/Darp.CodeEditor/compare/v0.9.1...v0.9.2) (2026-12-17)


### Bug Fixes

* complete members on a script's top level above a call ([#109](https://github.com/rosslight/Darp.CodeEditor/issues/109)) ([8869791](https://github.com/rosslight/Darp.CodeEditor/commit/88697913b818f54b92d5e96260389af267e63047))

## [0.9.1](https://github.com/rosslight/Darp.CodeEditor/compare/v0.9.0...v0.9.1) (2026-12-08)


### Bug Fixes

* keep native symbols and other languages out of a NativeAOT app's script API ([#107](https://github.com/rosslight/Darp.CodeEditor/issues/107)) ([c84c95d](https://github.com/rosslight/Darp.CodeEditor/commit/c84c95df4687e9208fa0bcd8b1aa52326e6c242d))

## [0.9.0](https://github.com/rosslight/Darp.CodeEditor/compare/v0.8.0...v0.9.0) (2026-12-08)


### ⚠ BREAKING CHANGES

* replace StreamJsonRpc with our own RPC layer for script bridges ([#105](https://github.com/rosslight/Darp.CodeEditor/issues/105))

### Features

* replace StreamJsonRpc with our own RPC layer for script bridges ([#105](https://github.com/rosslight/Darp.CodeEditor/issues/105)) ([cbd33f8](https://github.com/rosslight/Darp.CodeEditor/commit/cbd33f8e11833160b5e9bb28d6020bb769825750))

## [0.8.0](https://github.com/rosslight/Darp.CodeEditor/compare/v0.7.0...v0.8.0) (2026-12-03)


### Features

* let the session object end each C# script run ([#101](https://github.com/rosslight/Darp.CodeEditor/issues/101)) ([410b594](https://github.com/rosslight/Darp.CodeEditor/commit/410b5943946c2eb0299d89f2b2e28bd63249def7))

## [0.7.0](https://github.com/rosslight/Darp.CodeEditor/compare/v0.6.0...v0.7.0) (2026-12-03)


### Features

* report when a C# script run has started ([#100](https://github.com/rosslight/Darp.CodeEditor/issues/100)) ([c1d1dec](https://github.com/rosslight/Darp.CodeEditor/commit/c1d1decb70395eb452ecc588bac24660a8e6917a))


### Bug Fixes

* show a type's docs for its constructor that has none ([#98](https://github.com/rosslight/Darp.CodeEditor/issues/98)) ([4d5c207](https://github.com/rosslight/Darp.CodeEditor/commit/4d5c2079941a7f5029726441d2a79008863fb2f6))

## [0.6.0](https://github.com/rosslight/Darp.CodeEditor/compare/v0.5.0...v0.6.0) (2026-12-02)


### Features

* configure the C# script compiler with arguments and script analyzers ([#97](https://github.com/rosslight/Darp.CodeEditor/issues/97)) ([28f2eaf](https://github.com/rosslight/Darp.CodeEditor/commit/28f2eaf171770f6f82d2b992e23d6fd2f6395fd6))
* give the search bar the editor's own look, as Monaco's find widget ([#92](https://github.com/rosslight/Darp.CodeEditor/issues/92)) ([48fabbd](https://github.com/rosslight/Darp.CodeEditor/commit/48fabbd2b53034f18d731606ca6f7e93f664a015))


### Bug Fixes

* read theme colors by key from the theme, with Monaco's defaults ([#95](https://github.com/rosslight/Darp.CodeEditor/issues/95)) ([9ee2eb7](https://github.com/rosslight/Darp.CodeEditor/commit/9ee2eb7453bb19d0709c27ebf98261b1abbf7f4c))

## [0.5.0](https://github.com/rosslight/Darp.CodeEditor/compare/v0.4.0...v0.5.0) (2026-12-01)


### ⚠ BREAKING CHANGES

* keep the editor and Avalonia out of a script API ([#89](https://github.com/rosslight/Darp.CodeEditor/issues/89))

### Features

* add CodeLanguage.Jsonc for JSON with comments ([#83](https://github.com/rosslight/Darp.CodeEditor/issues/83)) ([171130c](https://github.com/rosslight/Darp.CodeEditor/commit/171130cc9246a63ab34e9eb1cbcb826f5e3af8a4))
* keep the editor and Avalonia out of a script API ([#89](https://github.com/rosslight/Darp.CodeEditor/issues/89)) ([e571b16](https://github.com/rosslight/Darp.CodeEditor/commit/e571b16a2c6015b84c07c9ba1811a0e75cf03f46))
* show every section of a symbol's XML docs in C# script hovers ([#81](https://github.com/rosslight/Darp.CodeEditor/issues/81)) ([13f5dc9](https://github.com/rosslight/Darp.CodeEditor/commit/13f5dc9815804ff5ddac12cb4f742b28809211f0))


### Bug Fixes

* ship the C# helpers through packaging tools ([#90](https://github.com/rosslight/Darp.CodeEditor/issues/90)) ([3ec0e4e](https://github.com/rosslight/Darp.CodeEditor/commit/3ec0e4eff8f3de2b82e1f9a635bbabed36b7c41f))
* show character references in hovers as their characters ([#82](https://github.com/rosslight/Darp.CodeEditor/issues/82)) ([3b8bbe3](https://github.com/rosslight/Darp.CodeEditor/commit/3b8bbe35e479b367c48a8ebb77041ed5e15c0746))

## [0.4.0](https://github.com/rosslight/Darp.CodeEditor/compare/v0.3.0...v0.4.0) (2026-12-01)


### Features

* **csharp:** complete method calls with parentheses and parameter hints ([#74](https://github.com/rosslight/Darp.CodeEditor/issues/74)) ([dbcc096](https://github.com/rosslight/Darp.CodeEditor/commit/dbcc0966f7aae115900aaaece697acb7a5c1f739))
* draw the editor's own scroll bars with marks for problems, matches and the caret ([#73](https://github.com/rosslight/Darp.CodeEditor/issues/73)) ([0300fc5](https://github.com/rosslight/Darp.CodeEditor/commit/0300fc5e842c7724513d81eb58ccdfd04b944257))
* show Loading… and No suggestions. when completion is asked for by key ([#80](https://github.com/rosslight/Darp.CodeEditor/issues/80)) ([5eab770](https://github.com/rosslight/Darp.CodeEditor/commit/5eab770a70051af44e227511f9ed2c654b5fb9d8))


### Bug Fixes

* **csharp:** list properties before methods and extension methods last ([#71](https://github.com/rosslight/Darp.CodeEditor/issues/71)) ([f718aa0](https://github.com/rosslight/Darp.CodeEditor/commit/f718aa02fed8169d175e54ae61bf9542917006d9))
* dim a problem's source in the hover's color and judge themes without a background ([#69](https://github.com/rosslight/Darp.CodeEditor/issues/69)) ([1431297](https://github.com/rosslight/Darp.CodeEditor/commit/1431297b542df54b75c8d864fb40982c49bb028e))

## [0.3.0](https://github.com/rosslight/Darp.CodeEditor/compare/v0.2.0...v0.3.0) (2026-11-30)


### Features

* compile C# scripts and deploy their helpers from the packages ([#61](https://github.com/rosslight/Darp.CodeEditor/issues/61)) ([4099303](https://github.com/rosslight/Darp.CodeEditor/commit/4099303a38b1d58eccfbe9bcea8797214e4352d3))
* **csharp:** signature card, .NET docs, import completion and typed completion rows ([#64](https://github.com/rosslight/Darp.CodeEditor/issues/64)) ([e47332c](https://github.com/rosslight/Darp.CodeEditor/commit/e47332c0c5e2d064a0b2bb7859e4633f55bfd93a))
* edit C# scripts with a Roslyn language server ([#60](https://github.com/rosslight/Darp.CodeEditor/issues/60)) ([96ea1f1](https://github.com/rosslight/Darp.CodeEditor/commit/96ea1f11f4ad209107d539d8c9870c935ced1c48))
* run C# scripts in sessions ([#63](https://github.com/rosslight/Darp.CodeEditor/issues/63)) ([c254220](https://github.com/rosslight/Darp.CodeEditor/commit/c254220ecc47c57d43936ea8fc525c4c025ad597))
* **sample:** turn the sample into a catalog of small samples ([#65](https://github.com/rosslight/Darp.CodeEditor/issues/65)) ([4065346](https://github.com/rosslight/Darp.CodeEditor/commit/40653464692b488d5fd3c7907bd50cec083cb7ee))


### Bug Fixes

* kill no children of a server or runner that has already exited ([#68](https://github.com/rosslight/Darp.CodeEditor/issues/68)) ([baa4f01](https://github.com/rosslight/Darp.CodeEditor/commit/baa4f01fbac277d9c67252d91c67dc88e84f6908))

## [0.2.0](https://github.com/rosslight/Darp.CodeEditor/compare/v0.1.0...v0.2.0) (2026-11-22)


### Features

* **sample:** add hotkey settings and show the YAML schema ([#56](https://github.com/rosslight/Darp.CodeEditor/issues/56)) ([31bb8df](https://github.com/rosslight/Darp.CodeEditor/commit/31bb8dfd90767f7ba7e5cf5e644a1742ec793328))
* ship an agent skill and rewrite the README ([#58](https://github.com/rosslight/Darp.CodeEditor/issues/58)) ([56f5f50](https://github.com/rosslight/Darp.CodeEditor/commit/56f5f501557e474562f9867eb12223f3f182de5d))

## 0.1.0 (2026-11-22)


### Features

* add the sample app ([#24](https://github.com/rosslight/Darp.CodeEditor/issues/24)) ([b6a5d83](https://github.com/rosslight/Darp.CodeEditor/commit/b6a5d831d5369ca95a19a4dfdba03db8ab415994))
* complete with codicons and show signature help from language servers ([#28](https://github.com/rosslight/Darp.CodeEditor/issues/28)) ([62d602a](https://github.com/rosslight/Darp.CodeEditor/commit/62d602ad269d461d9f7e5b9519b2f819824e0ba1))
* draft the public API of the v1 packages ([#15](https://github.com/rosslight/Darp.CodeEditor/issues/15)) ([7850f61](https://github.com/rosslight/Darp.CodeEditor/commit/7850f61a5e86455f7943714f6761ae5df1728815))
* edit as VS Code does, and search with limits ([#21](https://github.com/rosslight/Darp.CodeEditor/issues/21)) ([08193e8](https://github.com/rosslight/Darp.CodeEditor/commit/08193e8bb550cbaeeb58403fb8eb4726ef5caac1))
* edit by the language's rules, with undo by word, line commands and occurrences ([#45](https://github.com/rosslight/Darp.CodeEditor/issues/45)) ([d0a73ad](https://github.com/rosslight/Darp.CodeEditor/commit/d0a73ad7e995ce0d177871ec949e41ef133682ef))
* implement the editor control and background highlighting ([#20](https://github.com/rosslight/Darp.CodeEditor/issues/20)) ([a771d97](https://github.com/rosslight/Darp.CodeEditor/commit/a771d9717d83285acf8a2a95a9eb57b2cac61237))
* implement the language server client and diagnostics ([#25](https://github.com/rosslight/Darp.CodeEditor/issues/25)) ([9172688](https://github.com/rosslight/Darp.CodeEditor/commit/9172688edac50b3da3eab970dbe8811b8017a057))
* insert completion snippets with tab stops ([#30](https://github.com/rosslight/Darp.CodeEditor/issues/30)) ([33a2d3d](https://github.com/rosslight/Darp.CodeEditor/commit/33a2d3d613d2f98bc5486e61727b3be158a7090f))
* keep find to plain text and snippets to stops and placeholders ([#47](https://github.com/rosslight/Darp.CodeEditor/issues/47)) ([70011de](https://github.com/rosslight/Darp.CodeEditor/commit/70011dec1ab94726889c68d8d9d77ad8525c75df))
* rebuild completion and signature help as the editor's own ([#50](https://github.com/rosslight/Darp.CodeEditor/issues/50)) ([1650845](https://github.com/rosslight/Darp.CodeEditor/commit/16508456206107b4517b801b2666203660529444))
* rebuild the hover and step through problems with F8 ([#51](https://github.com/rosslight/Darp.CodeEditor/issues/51)) ([3d4a88d](https://github.com/rosslight/Darp.CodeEditor/commit/3d4a88d24ee1ec66c0ae4147f9180d7db5d9fb04))
* run the editor's keys as commands through Avalonia's key bindings ([#44](https://github.com/rosslight/Darp.CodeEditor/issues/44)) ([7fee51e](https://github.com/rosslight/Darp.CodeEditor/commit/7fee51e64dd68c014b9dca3b08f87304b19d9960))
* **sample:** connect the language servers that are installed ([#31](https://github.com/rosslight/Darp.CodeEditor/issues/31)) ([6774078](https://github.com/rosslight/Darp.CodeEditor/commit/6774078a72ad3d535aac2eb1aa6824885e23eea4))
* show completion, hover and signature help in the editor's own popups ([#48](https://github.com/rosslight/Darp.CodeEditor/issues/48)) ([fdf9677](https://github.com/rosslight/Darp.CodeEditor/commit/fdf967701e092a6bd9ff3ba7f5e268cb7262e1aa))
* show squiggles, hover and semantic colors from language servers ([#26](https://github.com/rosslight/Darp.CodeEditor/issues/26)) ([d1c9007](https://github.com/rosslight/Darp.CodeEditor/commit/d1c9007cb32f0440ffbc46e63229ddf88a8cc790))


### Bug Fixes

* compare benchmarks by process means, and skip cold-start allocations ([#19](https://github.com/rosslight/Darp.CodeEditor/issues/19)) ([18904c4](https://github.com/rosslight/Darp.CodeEditor/commit/18904c4e7754c56d4e4eea72c0bd839dd63e1f9c))
* keep an editor without a document quiet, and name the benchmark's real target ([#29](https://github.com/rosslight/Darp.CodeEditor/issues/29)) ([450eba0](https://github.com/rosslight/Darp.CodeEditor/commit/450eba00a08a5be698321258efcb25715cea0ea2))
* run CI to its end, keep tests off the wall clock, and color the first lines of a cold grammar ([#33](https://github.com/rosslight/Darp.CodeEditor/issues/33)) ([4d7527a](https://github.com/rosslight/Darp.CodeEditor/commit/4d7527a77abaecbc3176296c98cf9d0c5eebc6e2))
* skip coverage comments for forks and report uncompared benchmarks ([#18](https://github.com/rosslight/Darp.CodeEditor/issues/18)) ([fa4481b](https://github.com/rosslight/Darp.CodeEditor/commit/fa4481bfe3122cd552db2fb26816c85e2a7394cd))


### Performance Improvements

* lay out long lines once per keystroke, and keep the 3,000-character limit ([#22](https://github.com/rosslight/Darp.CodeEditor/issues/22)) ([52fdb03](https://github.com/rosslight/Darp.CodeEditor/commit/52fdb03e9459270624738098db565d4583d505fc))
