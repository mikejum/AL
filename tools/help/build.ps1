# СОБРАТЬ docs\Help.docx ИЗ КАТАЛОГА ПОМОЩИ (решение пользователя, 06.10.2026).
#
# Источник Помощи – русский каталог src\AL\ViewModels\HelpCatalog.cs (глава = заголовок Heading1, абзац = строка
# каталога, жирный \u0001…\u0002, «См. также:» – абзацем и ссылки абзацами). Документ – его зеркало и собирается
# этим сценарием: абзац с тем же текстом переносится из прежнего документа как есть (оформление не теряется),
# новые и изменённые строятся по образцу. После сборки документ сверяется с каталогом.
#
# Запуск из корня репозитория:  powershell -ExecutionPolicy Bypass -File tools\help\build.ps1
# Нужен perl из Git for Windows. Файл docs\Help.docx не должен быть открыт в Word.

$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..\..')
$perl = 'C:\Program Files\Git\usr\bin\perl.exe'
if (-not (Test-Path $perl)) { throw "Не найден perl: $perl" }
$docx = Join-Path $root 'docs\Help.docx'
$catalog = Join-Path $root 'src\AL\ViewModels\HelpCatalog.cs'
$work = Join-Path ([System.IO.Path]::GetTempPath()) ('al-help-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force $work | Out-Null

Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

function Run-Perl([string]$script, [string[]]$arguments, [string]$stdin, [string]$stdout) {
    $a = @("`"$(Join-Path $PSScriptRoot $script)`"") + ($arguments | ForEach-Object { "`"$_`"" })
    $p = Start-Process -FilePath $perl -ArgumentList $a -RedirectStandardInput $stdin -RedirectStandardOutput $stdout `
        -RedirectStandardError (Join-Path $work 'err.txt') -NoNewWindow -Wait -PassThru
    $err = Get-Content (Join-Path $work 'err.txt') -Raw -Encoding UTF8
    if ($err) { Write-Host $err.Trim() }
    if ($p.ExitCode -ne 0) { throw "perl ${script}: код $($p.ExitCode)" }
}

try {
    # 1. Прежний document.xml.
    $zip = [System.IO.Compression.ZipFile]::OpenRead($docx)
    try {
        $entry = $zip.GetEntry('word/document.xml')
        [System.IO.Compression.ZipFileExtensions]::ExtractToFile($entry, (Join-Path $work 'old.xml'))
    } finally { $zip.Dispose() }

    # 2. Текст каталога → новый document.xml.
    $empty = Join-Path $work 'empty.txt'; Set-Content $empty '' -NoNewline
    Run-Perl 'cat2txt.pl' @() $catalog (Join-Path $work 'catalog.txt')
    Run-Perl 'txt2docx.pl' @((Join-Path $work 'old.xml'), (Join-Path $work 'catalog.txt')) $empty (Join-Path $work 'new.xml')

    # 3. Сверка: текст нового документа = текст каталога (без хвостовых пробелов).
    Run-Perl 'docx2txt.pl' @() (Join-Path $work 'new.xml') (Join-Path $work 'check.txt')
    $a = Get-Content (Join-Path $work 'catalog.txt') -Encoding UTF8 | ForEach-Object { $_.TrimEnd() }
    $b = Get-Content (Join-Path $work 'check.txt') -Encoding UTF8 | ForEach-Object { $_.TrimEnd() }
    $diff = Compare-Object $a $b -SyncWindow 0
    if ($diff) { $diff | Select-Object -First 5 | Format-List | Out-String | Write-Host; throw 'Документ не сошёлся с каталогом – Help.docx не тронут.' }
    [xml](Get-Content (Join-Path $work 'new.xml') -Raw -Encoding UTF8) | Out-Null   # XML разбирается

    # 4. Упаковать: прежние части как есть, word/document.xml – новый. АРХИВ СОБИРАЕТСЯ ЗАНОВО (ошибка пользователя, 23.10.2026:
    # документ не открывался): прежде архив правился на месте (режим Update), и такой файл LibreOffice не загружал («source file
    # could not be loaded»), хотя части были целы; тот же текст, упакованный в новый архив, открывается. [Content_Types].xml – первым.
    $parts = [ordered]@{}
    $zip = [System.IO.Compression.ZipFile]::OpenRead($docx)
    try {
        foreach ($entry in $zip.Entries) {
            if ($entry.FullName -eq 'word/document.xml' -or $entry.FullName.EndsWith('/')) { continue }
            $ms = New-Object System.IO.MemoryStream
            $s = $entry.Open(); $s.CopyTo($ms); $s.Close()
            $parts[$entry.FullName] = $ms.ToArray()
        }
    } finally { $zip.Dispose() }
    $parts['word/document.xml'] = [System.IO.File]::ReadAllBytes((Join-Path $work 'new.xml'))
    $names = @('[Content_Types].xml') + @($parts.Keys | Where-Object { $_ -ne '[Content_Types].xml' })
    $tmp = Join-Path $work 'Help.docx'
    $zip = [System.IO.Compression.ZipFile]::Open($tmp, [System.IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($name in $names) {
            $e = $zip.CreateEntry($name, [System.IO.Compression.CompressionLevel]::Optimal)
            $bytes = $parts[$name]
            $s = $e.Open(); $s.Write($bytes, 0, $bytes.Length); $s.Close()
        }
    } finally { $zip.Dispose() }
    Copy-Item $tmp $docx -Force
    Write-Host "Готово: $docx собран из каталога ($($a.Count) абзацев с заголовками)."
} finally {
    $tempRoot = [System.IO.Path]::GetFullPath([System.IO.Path]::GetTempPath()).TrimEnd('\') + '\'
    $resolvedWork = [System.IO.Path]::GetFullPath($work)
    if (!$resolvedWork.StartsWith($tempRoot, [System.StringComparison]::OrdinalIgnoreCase) -or
        [System.IO.Path]::GetFileName($resolvedWork) -notmatch '^al-help-[0-9a-f]{32}$') {
        throw "Отказ от удаления временной папки вне ожидаемого пути: $resolvedWork"
    }
    Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
}
