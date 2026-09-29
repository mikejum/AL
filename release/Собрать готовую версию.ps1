# ============================================================================
#  СБОРКА ГОТОВОЙ ВЕРСИИ AL (решение пользователя, 19.09.2026).
#
#  Результат – архив «AL ДД.ММ.ГГГГ.zip» на рабочем столе (или в папке -Out). Внутри одна
#  папка AL: программа (Release, без отладочных файлов), чистая база base.accdb рядом с ней,
#  appsettings.json с путём .\base.accdb («своя база программы»), README.md (для пользователя,
#  из release\README.md), README_programmer.md (README.md репозитория), LICENSE (GPL-3.0, решение
#  пользователя 29.09.2026) и папка docs (документы
#  проекта: Help.docx – Помощь, «Модель AL.md» – формальное описание учётной модели; решение
#  пользователя, 26.09.2026). Больше ничего.
#
#  Порядок:
#   1) собирается ЗАКОММИЧЕННОЕ состояние (git archive HEAD) – никакого мусора рабочей папки
#      (bin, obj, .vs, *.bak, «Rubbish», «_откат»); незакоммиченные правки – отказ (ключ
#      -AllowDirty собирает HEAD всё равно, правки в сборку не попадут);
#   2) dotnet publish -c Release, без .pdb;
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

function Step($text) { Write-Host "`n== $text" -ForegroundColor Cyan }

# ---------- 1. состояние репозитория ----------
Step 'Проверка репозитория'
$dirty = git -C $repo status --porcelain
if ($dirty -and -not $AllowDirty) {
    Write-Host $dirty
    throw 'Есть незакоммиченные правки: сборка идёт из коммита, и они в неё не попадут. Закоммитьте их или запустите с ключом -AllowDirty.'
}
$commit = (git -C $repo rev-parse --short HEAD).Trim()
$branch = (git -C $repo rev-parse --abbrev-ref HEAD).Trim()
Write-Host "Коммит $commit (ветка $branch)"

# ---------- имя архива: дата, без перезаписи ----------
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
    git -C $repo archive --format=zip -o $srcZip HEAD
    if ($LASTEXITCODE -ne 0) { throw 'git archive не удался' }
    Expand-Archive -LiteralPath $srcZip -DestinationPath $src

    # ---------- 3. публикация Release ----------
    Step 'Сборка Release'
    dotnet publish (Join-Path $src 'src\AL\AL.csproj') -c Release -o $stage `
        --self-contained false -p:DebugType=None -p:DebugSymbols=false -nologo -v q -clp:ErrorsOnly
    if ($LASTEXITCODE -ne 0) { throw 'dotnet publish не удался' }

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
    $json = [IO.File]::ReadAllText($settings)
    $patched = [regex]::Replace($json, '"Path"\s*:\s*"[^"]*"', '"Path": ".\\base.accdb"')
    if ($patched -eq $json -and $json -notmatch '"Path"\s*:\s*"\.\\\\base\.accdb"') { throw 'в appsettings.json не найден путь к базе' }
    [IO.File]::WriteAllText($settings, $patched, (New-Object Text.UTF8Encoding($false)))

    $base = Join-Path $stage 'base.accdb'
    Copy-Item -LiteralPath (Join-Path $src 'base.accdb') -Destination $base -Force
    $conn = New-Object System.Data.OleDb.OleDbConnection "Provider=Microsoft.ACE.OLEDB.12.0;Data Source=$base;Mode=Read"
    $conn.Open()
    try {
        foreach ($table in 'Объекты', 'Операции', 'Операционные блоки') {
            $cmd = $conn.CreateCommand(); $cmd.CommandText = "SELECT COUNT(*) FROM [$table]"
            $rows = [int]$cmd.ExecuteScalar()
            if ($rows -ne 0) { throw "эталон base.accdb не пуст: в «$table» $rows строк" }
        }
    }
    finally { $conn.Close() }
    [System.Data.OleDb.OleDbConnection]::ReleaseObjectPool()
    Remove-Item -LiteralPath ([IO.Path]::ChangeExtension($base, '.laccdb')) -ErrorAction SilentlyContinue
    Write-Host '  эталон пуст'

    # ---------- 6. README ----------
    Copy-Item -LiteralPath (Join-Path $src 'release\README.md') -Destination (Join-Path $stage 'README.md')
    Copy-Item -LiteralPath (Join-Path $src 'README.md') -Destination (Join-Path $stage 'README_programmer.md')
    # Текст лицензии GPL-3.0 – рядом с программой: GPL требует передавать его вместе с exe
    # (решение пользователя, 29.09.2026).
    Copy-Item -LiteralPath (Join-Path $src 'LICENSE') -Destination (Join-Path $stage 'LICENSE')

    # ---------- 6а. документы проекта (решение пользователя, 26.09.2026) ----------
    # Вся папка docs – как лежит в коммите: Help.docx (исходник Помощи) и то, что появится.
    Copy-Item -LiteralPath (Join-Path $src 'docs') -Destination (Join-Path $stage 'docs') -Recurse

    # ---------- 7. архив ----------
    Step 'Архив'
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::CreateFromDirectory((Split-Path -Parent $stage), $zip,
        [IO.Compression.CompressionLevel]::Optimal, $false)

    $archive = [IO.Compression.ZipFile]::OpenRead($zip)
    try {
        $names = $archive.Entries | ForEach-Object { $_.FullName -replace '\\', '/' }
        foreach ($must in 'AL/AL.exe', 'AL/base.accdb', 'AL/appsettings.json', 'AL/README.md', 'AL/README_programmer.md', 'AL/LICENSE', 'AL/docs/Help.docx', 'AL/docs/Модель AL.md') {
            if ($names -notcontains $must) { throw "в архиве нет $must" }
        }
        $count = $archive.Entries.Count
    }
    finally { $archive.Dispose() }

    $size = [math]::Round((Get-Item -LiteralPath $zip).Length / 1MB, 1)
    Write-Host "`nГотово: $zip ($count файлов, $size МБ, коммит $commit)" -ForegroundColor Green
}
finally {
    Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}
