# Third-party notices

Darp.CodeEditor ships files from other projects. Their licenses follow.

## Visual Studio Code

The grammars, language configurations and color themes in `Languages/` and `Themes/` are copied unchanged from
Visual Studio Code, release tag `1.145.0` (https://github.com/microsoft/vscode/tree/1.145.0/extensions): the
extensions `json`, `xml`, `yaml` and `theme-defaults`. Only the file names changed.

The ranking of completion items in `Darp.CodeEditor.Lsp.dll` ports VS Code's fuzzy matching, `fuzzyScore` and
`anyScore` in `src/vs/base/common/filters.ts` at the same tag, under the same license.

```
MIT License

Copyright (c) 2015 - present Microsoft Corporation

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
```

## Grammars that Visual Studio Code converted from other projects

Each grammar file names its source in `information_for_contributors`. The notices below are those of Visual Studio
Code's `ThirdPartyNotices.txt` at the same tag.

### microsoft/vscode-JSON.tmLanguage

`Languages/json.tmLanguage.json`, from https://github.com/microsoft/vscode-JSON.tmLanguage

```
vscode-JSON.tmLanguage

Copyright (c) Microsoft Corporation

All rights reserved.

MIT License

Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated
documentation files (the ""Software""), to deal in the Software without restriction, including without limitation
the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software,
and to permit persons to whom the Software is furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED *AS IS*, WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED
TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL
THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF
CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
```

### atom/language-xml

`Languages/xml.tmLanguage.json`, from https://github.com/atom/language-xml

```
The MIT License (MIT)

Copyright (c) 2014 GitHub Inc.

Permission is hereby granted, free of charge, to any person obtaining
a copy of this software and associated documentation files (the
"Software"), to deal in the Software without restriction, including
without limitation the rights to use, copy, modify, merge, publish,
distribute, sublicense, and/or sell copies of the Software, and to
permit persons to whom the Software is furnished to do so, subject to
the following conditions:

The above copyright notice and this permission notice shall be
included in all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND,
EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF
MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND
NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE
LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION
OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION
WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.


This package was derived from a TextMate bundle located at
https://github.com/textmate/xml.tmbundle and distributed under the following
license, located in `README.mdown`:

Permission to copy, use, modify, sell and distribute this
software is granted. This software is provided "as is" without
express or implied warranty, and with no claim as to its
suitability for any purpose.
```

### RedCMD/YAML-Syntax-Highlighter

`Languages/yaml.tmLanguage.json`, `yaml-1.0`, `yaml-1.1`, `yaml-1.2`, `yaml-1.3` and `yaml-embedded.tmLanguage.json`,
from https://github.com/RedCMD/YAML-Syntax-Highlighter

```
MIT License

Copyright 2024 RedCMD

Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files (the "Software"), to deal in the Software without restriction, including without limitation the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
```

## Codicons

The completion icons, the icons of a diagnostic's severity in the hover, and the search bar's icons are VS Code's
codicons, from the npm package `@vscode/codicons` 0.0.46-24 (https://github.com/microsoft/vscode-codicons). The path data of these SVG files in its `src/icons` folder is copied
unchanged and drawn as vector shapes: `symbol-key`, `symbol-method`, `symbol-field`, `symbol-variable`,
`symbol-class`, `symbol-interface`, `symbol-namespace`, `symbol-property`, `symbol-ruler`, `symbol-enum`,
`symbol-keyword`, `symbol-snippet`, `symbol-color`, `symbol-file`, `go-to-file`, `folder`, `symbol-enum-member`,
`symbol-constant`, `symbol-structure`, `symbol-event`, `symbol-operator`, `symbol-parameter`, `error`, `warning`,
`info`, `chevron-right`, `chevron-down`, `case-sensitive`, `whole-word`, `arrow-up`, `arrow-down`, `close`, `replace`
and `replace-all`. The designs are not changed.

```
Codicons, copyright (c) Microsoft Corporation.

Licensed under the Creative Commons Attribution 4.0 International license (CC BY 4.0):
https://creativecommons.org/licenses/by/4.0/
```
