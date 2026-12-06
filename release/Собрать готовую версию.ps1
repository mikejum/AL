# ============================================================================
#  СБОРКА ГОТОВОЙ ВЕРСИИ AL (решение пользователя, 19.09.2026).
#
#  Результат – архив «AL ДД.ММ.ГГГГ.zip» на рабочем столе (или в папке -Out). Внутри одна
#  папка AL: программа (Release, без отладочных файлов), чистая база base.accdb рядом с ней,
#  appsettings.json с путём .\base.accdb («своя база программы»), README.md (для пользователя,
#  из release\README.md), README_programmer.md (README.md репозитория), LICENSE (SUL 1.0, решение
#  пользователя 28.11.2026), THIRD-PARTY-NOTICES.txt (лицензии сторонних компонентов – PDFsharp, OxyPlot, MIT), default-reports.json (отчёты готовой версии из
#  release\default-reports.json – программа заводит их при запуске, каждый один раз; 16.10.2026), default-pics (картинки иконок из release\pictures – программа копирует их в pics при первом
#  запуске и при очистке базы; 23.10.2026) и папка docs (документы
#  проекта: ТОЛЬКО Help.docx – зеркало встроенной Помощи и «Модель AL.md» – техническое
#  описание учётной модели. Help.odt, журналы обновлений, аудиты и замеры не включаются.
#  Нулевой объект (Assets/zero-object.gif) встроен в AL.dll и сверяется с исходным GIF.
#
#  Порядок:
#   1) собирается ЗАКОММИЧЕННОЕ состояние (git archive HEAD) – никакого мусора рабочей папки
#      (bin, obj, .vs, *.bak, «Rubbish», «_откат»); незакоммиченные правки – отказ (ключ
#      -AllowDirty собирает HEAD всё равно, правки в сборку не попадут);
#   2) автономный single-file EXE для win-x64 (включая .NET и DLL), без .pdb;
#   3) база – эталон base.accdb из того же коммита; проверяется, что он пуст (объектов и
#      операций нет), иначе отказ;
#   4) архив НИКОГДА не перезаписывается: прежние сборки остаются нетронутыми, при совпадении
#      имени добавляется «(2)», «(3)»…;
#   5) архив проверяется: папка AL, AL.exe, база, README, docs\Help.docx, docs\Модель AL.md;
#      временная папка удаляется.
#
#  Запуск: двойной щелчок по «Собрать готовую версию.bat» в корне репозитория, либо
#    powershell -ExecutionPolicy Bypass -File "release\Собрать готовую версию.ps1" [-Out <папка>] [-AllowDirty]
# ============================================================================
param(
    [string]$Out = [Environment]::GetFolderPath('Desktop'),
    [switch]$AllowDirty
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
Add-Type -AssemblyName System.IO.Compression.FileSystem
Add-Type -AssemblyName System.Drawing

function Step($text) { Write-Host "`n== $text" -ForegroundColor Cyan }

function Assert-HelpMatchesCatalog([string]$CatalogPath, [string]$DocumentPath) {
    $code = [IO.File]::ReadAllText($CatalogPath)
    $ru = [regex]::Match($code, 'public static readonly IReadOnlyList<HelpArticle> Ru = new HelpArticle\[\]\s*\{(.*?)\r?\n    \};', 'Singleline')
    if (-not $ru.Success) { throw 'в каталоге Помощи не найден массив Ru' }
    $expected = New-Object 'Collections.Generic.List[string]'
    $related = New-Object 'Collections.Generic.List[string]'
    $part = -1; $title = $false
    foreach ($token in [regex]::Matches($ru.Groups[1].Value, 'new HelpArticle\(|new\[\]|"(?:[^"\\]|\\.)*"')) {
        if ($token.Value -eq 'new HelpArticle(') {
            if ($related.Count -gt 0) { $expected.Add('См. также:'); $expected.AddRange($related); $related.Clear() }
            $part = -1; $title = $true; continue
        }
        if ($token.Value -eq 'new[]') { $part++; continue }
        $text = $token.Value.Substring(1, $token.Value.Length - 2).Replace('\"', '"').Replace('\\', '\').TrimEnd()
        if ($title) { $expected.Add('# ' + $text); $title = $false }
        elseif ($part -eq 0) { $expected.Add($text) }
        elseif ($part -eq 1) { $related.Add($text) }
        else { throw 'неизвестный формат каталога Помощи' }
    }
    if ($related.Count -gt 0) { $expected.Add('См. также:'); $expected.AddRange($related) }
    $actual = New-Object 'Collections.Generic.List[string]'
    $doc = [IO.Compression.ZipFile]::OpenRead($DocumentPath)
    try {
        $entry = $doc.GetEntry('word/document.xml')
        if ($null -eq $entry) { throw 'в Help.docx нет word/document.xml' }
        $reader = New-Object IO.StreamReader($entry.Open())
        try { [xml]$xml = $reader.ReadToEnd() } finally { $reader.Dispose() }
        $ns = New-Object Xml.XmlNamespaceManager($xml.NameTable)
        $ns.AddNamespace('w', 'http://schemas.openxmlformats.org/wordprocessingml/2006/main')
        foreach ($p in $xml.SelectNodes('//w:body//w:p', $ns)) {
            $text = ''; $bold = $false
            foreach ($run in $p.SelectNodes('.//w:r', $ns)) {
                $runText = ''
                # В каталоге разрыв строки записан литералом \n, в документе – элементом w:br.
                foreach ($node in $run.SelectNodes('w:t|w:tab|w:br', $ns)) {
                    if ($node.LocalName -eq 'br') { $runText += '\n' }
                    elseif ($node.LocalName -eq 'tab') { $runText += "`t" }
                    else { $runText += $node.InnerText }
                }
                if ($runText.Length -eq 0) { continue }
                $b = $run.SelectSingleNode('w:rPr/w:b', $ns)
                $isBold = $null -ne $b -and $b.GetAttribute('val', $ns.LookupNamespace('w')) -notin @('0', 'false', 'off')
                if ($isBold -and -not $bold) { $text += '\u0001' }
                if (-not $isBold -and $bold) { $text += '\u0002' }
                $bold = $isBold; $text += $runText
            }
            if ($bold) { $text += '\u0002' }
            $heading = $p.SelectSingleNode('w:pPr/w:pStyle[@w:val="Heading1"]', $ns)
            if ($null -ne $heading) { $text = '# ' + $text }
            $actual.Add($text.TrimEnd())
        }
    } finally { $doc.Dispose() }
    if ($expected.Count -ne $actual.Count) { throw "Help.docx не соответствует Помощи: $($actual.Count) абзацев вместо $($expected.Count). Обновите документ через tools\help\build.ps1." }
    for ($i = 0; $i -lt $expected.Count; $i++) {
        if ($expected[$i] -cne $actual[$i]) { throw "Help.docx не соответствует Помощи, абзац $($i + 1). Обновите документ через tools\help\build.ps1." }
    }
    if ($expected.Count -eq 0) { throw 'каталог Помощи пуст' }
    Write-Host "  Help.docx соответствует Помощи: $($expected.Count) абзацев"
}

function Assert-EmbeddedAsset([string]$AssemblyPath, [string]$ResourceName, [string]$SourcePath) {
    # Загрузка из байтов не держит файл AL.dll открытым и не запускает приложение.
    $assembly = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($AssemblyPath))
    $stream = $assembly.GetManifestResourceStream('AL.g.resources')
    if ($null -eq $stream) { throw 'в AL.dll нет ресурсов WPF' }
    $reader = New-Object Resources.ResourceReader($stream)
    try {
        $resource = @($reader.GetEnumerator() | Where-Object { $_.Key -ceq $ResourceName })
        if ($resource.Count -ne 1) { throw "в AL.dll нет ресурса $ResourceName" }
        $sha = [Security.Cryptography.SHA256]::Create()
        try {
            $embeddedHash = [BitConverter]::ToString($sha.ComputeHash($resource[0].Value))
            $sourceHash = [BitConverter]::ToString($sha.ComputeHash([IO.File]::ReadAllBytes($SourcePath)))
        } finally { $sha.Dispose() }
        if ($embeddedHash -cne $sourceHash) { throw "ресурс $ResourceName не соответствует исходнику" }
    } finally { $reader.Dispose() }
    Write-Host "  встроенный ресурс проверен: $ResourceName"
}

function Assert-ReleaseArchive([string]$ArchivePath, [string]$StagePath, [string[]]$RequiredFiles) {
    $archive = [IO.Compression.ZipFile]::OpenRead($ArchivePath)
    try {
        $entries = @{}
        foreach ($entry in $archive.Entries) {
            $name = $entry.FullName -replace '\\', '/'
            if ($name.EndsWith('/')) { continue }
            if ($entries.ContainsKey($name)) { throw "повтор файла в архиве: $name" }
            $entries[$name] = $entry
        }
        foreach ($required in $RequiredFiles) {
            if (-not $entries.ContainsKey("AL/$required")) { throw "в архиве нет AL/$required" }
        }
        # Проверяется каждый опубликованный файл, а не только несколько примеров.
        $files = @(Get-ChildItem -LiteralPath $StagePath -Recurse -File)
        if ($entries.Count -ne $files.Count) { throw 'в архиве есть посторонние файлы' }
        foreach ($file in $files) {
            $relative = $file.FullName.Substring($StagePath.Length).TrimStart('\') -replace '\\', '/'
            $name = "AL/$relative"
            if (-not $entries.ContainsKey($name)) { throw "в архиве нет $name" }
            if ($entries[$name].Length -ne $file.Length) { throw "неверный размер файла в архиве: $name" }
            $stream = $entries[$name].Open()
            $sha = [Security.Cryptography.SHA256]::Create()
            try {
                $zipHash = [BitConverter]::ToString($sha.ComputeHash($stream))
                $sourceStream = [IO.File]::OpenRead($file.FullName)
                try { $sourceHash = [BitConverter]::ToString($sha.ComputeHash($sourceStream)) }
                finally { $sourceStream.Dispose() }
            }
            finally { $stream.Dispose(); $sha.Dispose() }
            if ($zipHash -cne $sourceHash) { throw "повреждён файл в архиве: $name" }
        }
        return $entries.Count
    }
    finally { $archive.Dispose() }
}

# ---------- 1. состояние репозитория ----------
Step 'Проверка репозитория'
if (-not [Environment]::Is64BitProcess) { throw 'Нужен 64-разрядный Windows PowerShell: провайдер Access имеет разрядность x64. Запустите bat-файл.' }
Get-Command git, dotnet -ErrorAction Stop | Out-Null
$dirty = git -C $repo status --porcelain
if ($LASTEXITCODE -ne 0) { throw 'git status не удался' }
if ($dirty -and -not $AllowDirty) {
    Write-Host $dirty
    throw 'Есть незакоммиченные правки: сборка идёт из коммита, и они в неё не попадут. Закоммитьте их или запустите с ключом -AllowDirty.'
}
$commit = (git -C $repo rev-parse --short HEAD).Trim()
if ($LASTEXITCODE -ne 0) { throw 'не удалось определить коммит' }
$branch = (git -C $repo rev-parse --abbrev-ref HEAD).Trim()
Write-Host "Коммит $commit (ветка $branch)"

# ---------- имя архива: дата, без перезаписи ----------
$Out = [IO.Path]::GetFullPath($Out)
New-Item -ItemType Directory -Path $Out -Force | Out-Null
$date = Get-Date -Format 'dd.MM.yyyy'
$zip = Join-Path $Out "AL $date.zip"
$n = 2
while (Test-Path -LiteralPath $zip) {
    $zip = Join-Path $Out "AL $date ($n).zip"
    $n++
}

$work = Join-Path $env:TEMP ('AL-release-' + [guid]::NewGuid().ToString('N'))
$src = Join-Path $work 'src'
$stage = Join-Path $work 'stage\AL'
New-Item -ItemType Directory -Force -Path $src, $stage | Out-Null

try {
    # ---------- 2. чистые исходники коммита ----------
    Step 'Исходники из коммита'
    $srcZip = Join-Path $work 'src.zip'
    # Только входные данные релиза: тесты, отчёты прогонов и рабочий мусор даже не распаковываются.
    git -C $repo archive --format=zip -o $srcZip HEAD -- src/AL global.json base.accdb README.md LICENSE THIRD-PARTY-NOTICES.txt release/README.md release/default-reports.json release/pictures docs/Help.docx 'docs/Модель AL.md'
    if ($LASTEXITCODE -ne 0) { throw 'git archive не удался' }
    [IO.Compression.ZipFile]::ExtractToDirectory($srcZip, $src)
    Assert-HelpMatchesCatalog (Join-Path $src 'src\AL\ViewModels\HelpCatalog.cs') (Join-Path $src 'docs\Help.docx')

    # ---------- 3. публикация Release ----------
    Step 'Сборка Release'
    dotnet publish (Join-Path $src 'src\AL\AL.csproj') -c Release -o $stage `
        -p:PublishProfile=Standalone-win-x64 -p:DebugType=None -p:DebugSymbols=false -nologo -v q -clp:ErrorsOnly
    if ($LASTEXITCODE -ne 0) { throw 'dotnet publish не удался' }
    # Проверяем ту сборку, которая вошла в bundle: отдельной AL.dll в публикации уже нет.
    Assert-EmbeddedAsset (Join-Path $src 'src\AL\bin\Release\net8.0-windows\win-x64\AL.dll') 'assets/zero-object.gif' (Join-Path $src 'src\AL\Assets\zero-object.gif')
    $looseLibraries = @(Get-ChildItem -LiteralPath $stage -Recurse -File | Where-Object {
        $_.Extension -eq '.dll' -or $_.Name -match '\.(deps|runtimeconfig)\.json$'
    })
    if ($looseLibraries.Count -gt 0 -or (Test-Path -LiteralPath (Join-Path $stage 'runtimes'))) {
        throw 'Релиз должен содержать библиотеки и .NET внутри AL.exe, без внешних DLL и runtimes.'
    }

    # ---------- 4. уборка: только программа ----------
    Step 'Уборка'
    # ⚠️ Не -Include: в Windows PowerShell 5.1 он вместе с -LiteralPath не фильтрует вовсе, и
    # удалилось бы всё (так и вышло при первом запуске, 19.09.2026).
    $junk = '\.(pdb|log|bak|tmp|laccdb)$|^settings.*\.json$'
    Get-ChildItem -LiteralPath $stage -Recurse -File | Where-Object { $_.Name -match $junk } |
        ForEach-Object { Write-Host "  удалён $($_.Name)"; Remove-Item -LiteralPath $_.FullName -Force }

    # ---------- 5. своя база программы ----------
    Step 'База и настройки'
    $settings = Join-Path $stage 'appsettings.json'
    $configuration = [IO.File]::ReadAllText($settings) | ConvertFrom-Json
    if ($null -eq $configuration.Database -or $null -eq $configuration.Database.PSObject.Properties['Path']) { throw 'в appsettings.json не найден Database.Path' }
    $configuration.Database.Path = '.\base.accdb'

    $base = Join-Path $stage 'base.accdb'
    Copy-Item -LiteralPath (Join-Path $src 'base.accdb') -Destination $base -Force
    $conn = New-Object System.Data.OleDb.OleDbConnection "Provider=Microsoft.ACE.OLEDB.12.0;Data Source=$base;Mode=Read;OLE DB Services=-4"
    try {
        $conn.Open()
        foreach ($table in 'Объекты', 'Операции', 'Операционные блоки') {
            $cmd = $conn.CreateCommand()
            try { $cmd.CommandText = "SELECT COUNT(*) FROM [$table]"; $rows = [int]$cmd.ExecuteScalar() }
            finally { $cmd.Dispose() }
            if ($rows -ne 0) { throw "эталон base.accdb не пуст: в «$table» $rows строк" }
        }
    }
    finally { $conn.Dispose() }
    [System.Data.OleDb.OleDbConnection]::ReleaseObjectPool()
    Remove-Item -LiteralPath ([IO.Path]::ChangeExtension($base, '.laccdb')) -ErrorAction SilentlyContinue
    $configuration.Database | Add-Member -NotePropertyName SeedSha256 -NotePropertyValue (Get-FileHash -LiteralPath $base -Algorithm SHA256).Hash -Force
    [IO.File]::WriteAllText($settings, ($configuration | ConvertTo-Json -Depth 20), (New-Object Text.UTF8Encoding($false)))
    Write-Host '  эталон пуст'

    # ---------- 6. README ----------
    Copy-Item -LiteralPath (Join-Path $src 'release\README.md') -Destination (Join-Path $stage 'README.md')
    Copy-Item -LiteralPath (Join-Path $src 'README.md') -Destination (Join-Path $stage 'README_programmer.md')
    # Текст SUL 1.0 передаётся вместе с программой; пояснение о платных услугах — в README.
    # (решение пользователя, 28.11.2026).
    Copy-Item -LiteralPath (Join-Path $src 'LICENSE') -Destination (Join-Path $stage 'LICENSE')
    # Лицензии сторонних компонентов (PDFsharp, OxyPlot – MIT: уведомление обязано идти с программой; 14.10.2026, 23.10.2026).
    $notices = Join-Path $src 'THIRD-PARTY-NOTICES.txt'
    foreach ($component in 'PDFsharp', 'OxyPlot') {
        if (-not (Select-String -LiteralPath $notices -Pattern $component -SimpleMatch -Quiet)) { throw "в THIRD-PARTY-NOTICES.txt нет лицензии $component" }
    }
    Copy-Item -LiteralPath $notices -Destination (Join-Path $stage 'THIRD-PARTY-NOTICES.txt')
    # Отчёты готовой версии (решение пользователя, 16.10.2026): программа заводит их при запуске, каждый один раз (DefaultReports).
    # Файл обязан читаться: испорченный программа молча пропустила бы.
    $reports = Join-Path $src 'release\default-reports.json'
    if (-not (Test-Path -LiteralPath $reports)) { throw 'нет release\default-reports.json' }
    $parsed = Get-Content -LiteralPath $reports -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($null -eq $parsed.PSObject.Properties['TraceReports']) { throw 'в release\default-reports.json нет раздела TraceReports' }
    Copy-Item -LiteralPath $reports -Destination (Join-Path $stage 'default-reports.json')
    if ($null -eq $parsed.PSObject.Properties['BalanceReports']) { throw 'в release\default-reports.json нет раздела BalanceReports' }
    if ($null -eq $parsed.PSObject.Properties['Forms']) { throw 'в release\default-reports.json нет раздела Forms' }
    Write-Host ("  отчётов готовой версии: «Остатки и обороты» – " + @($parsed.BalanceReports).Count + ", «Трассировка» – " + @($parsed.TraceReports).Count + ", «Формы» – " + @($parsed.Forms).Count)
    # Картинки иконок готовой версии (решение пользователя, 23.10.2026): программа копирует их в pics при первом запуске и при очистке базы.
    $pictures = Join-Path $src 'release\pictures'
    $pictureFiles = @(Get-ChildItem -LiteralPath $pictures -Filter '*.png' -File -ErrorAction SilentlyContinue)
    $pictureCount = $pictureFiles.Count
    if ($pictureCount -eq 0) { throw 'нет картинок в release\pictures' }
    if (-not (Select-String -LiteralPath $notices -Pattern 'Fluent Emoji' -SimpleMatch -Quiet)) { throw 'в THIRD-PARTY-NOTICES.txt нет лицензий картинок' }
    $pictureTarget = Join-Path $stage 'default-pics'
    New-Item -ItemType Directory -Path $pictureTarget -Force | Out-Null
    foreach ($picture in $pictureFiles) {
        $stream = [IO.File]::OpenRead($picture.FullName)
        try {
            $header = New-Object byte[] 8; $read = $stream.Read($header, 0, 8)
            if ($read -ne 8 -or [BitConverter]::ToString($header) -ne '89-50-4E-47-0D-0A-1A-0A') { throw "повреждена PNG-картинка: $($picture.Name)" }
            $stream.Position = 0
            $image = [Drawing.Image]::FromStream($stream, $false, $true)
            try { if ($image.Width -lt 1 -or $image.Height -lt 1) { throw "пустая картинка: $($picture.Name)" } }
            finally { $image.Dispose() }
        }
        finally { $stream.Dispose() }
        Copy-Item -LiteralPath $picture.FullName -Destination $pictureTarget
    }
    Write-Host ("  картинок иконок: " + $pictureCount)

    # ---------- 6а. документы проекта (решение пользователя, 26.09.2026) ----------
    $documents = @('Help.docx', 'Модель AL.md')
    $documentTarget = Join-Path $stage 'docs'
    New-Item -ItemType Directory -Path $documentTarget -Force | Out-Null
    foreach ($document in $documents) { Copy-Item -LiteralPath (Join-Path $src "docs\$document") -Destination $documentTarget }
    foreach ($file in Get-ChildItem -LiteralPath $stage -Recurse -File) {
        $relative = $file.FullName.Substring($stage.Length).TrimStart('\') -replace '\\', '/'
        $fixed = $relative -in @('AL.exe', 'base.accdb', 'appsettings.json',
            'README.md', 'README_programmer.md', 'LICENSE', 'THIRD-PARTY-NOTICES.txt', 'default-reports.json', 'docs/Help.docx', 'docs/Модель AL.md')
        $picture = $relative -match '^default-pics/[^/]+\.png$'
        if (-not ($fixed -or $picture)) { throw "посторонний файл в релизе: $relative (корень: $stage; файл: $($file.FullName))" }
    }

    # ---------- 7. архив ----------
    Step 'Архив'
    # Сначала проверяется временный архив: неудачная сборка не оставляет «готовый» ZIP.
    $temporaryZip = Join-Path $work 'release.zip'
    [IO.Compression.ZipFile]::CreateFromDirectory((Split-Path -Parent $stage), $temporaryZip,
        [IO.Compression.CompressionLevel]::Optimal, $false)

    $required = @('AL.exe', 'base.accdb', 'appsettings.json',
        'README.md', 'README_programmer.md', 'LICENSE', 'THIRD-PARTY-NOTICES.txt',
        'default-reports.json', 'default-pics/Яблоко.png', 'docs/Help.docx', 'docs/Модель AL.md')
    foreach ($file in $pictureFiles) {
        $required += 'default-pics/' + ($file.FullName.Substring($pictures.Length).TrimStart('\') -replace '\\', '/')
    }
    $count = Assert-ReleaseArchive $temporaryZip $stage $required
    # CreateNew исключает перезапись, даже если другой процесс занял имя после проверки.
    $destination = [IO.File]::Open($zip, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
    try {
        $source = [IO.File]::OpenRead($temporaryZip)
        try { $source.CopyTo($destination) } finally { $source.Dispose() }
    } catch {
        $destination.Dispose()
        Remove-Item -LiteralPath $zip -Force
        throw
    } finally { $destination.Dispose() }

    $size = [math]::Round((Get-Item -LiteralPath $zip).Length / 1MB, 1)
    Write-Host "`nГотово: $zip ($count файлов, $size МБ, коммит $commit)" -ForegroundColor Green
}
finally {
    $tempRoot = [IO.Path]::GetFullPath($env:TEMP).TrimEnd('\') + '\'
    $resolvedWork = [IO.Path]::GetFullPath($work)
    if (-not $resolvedWork.StartsWith($tempRoot, [StringComparison]::OrdinalIgnoreCase) -or
        [IO.Path]::GetFileName($resolvedWork) -notmatch '^AL-release-[0-9a-f]{32}$') {
        throw "Отказ от удаления временной папки вне ожидаемого пути: $resolvedWork"
    }
    Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}
