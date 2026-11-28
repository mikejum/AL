param([Parameter(Mandatory)][string]$Russian, [Parameter(Mandatory)][string]$English,
    [datetime]$Revision = (Get-Date))
$ErrorActionPreference = 'Stop'
$revisionText = $Revision.ToString('dd.MM.yyyy')
Add-Type -AssemblyName Microsoft.CodeAnalysis.CSharp
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$ruPath = Join-Path $root 'src/AL/ViewModels/HelpCatalog.cs'
$enPath = Join-Path $root 'src/AL/ViewModels/HelpCatalogEn.cs'
$oldCode = [IO.File]::ReadAllText($ruPath)
$ru = @(Get-Content -LiteralPath $Russian -Raw -Encoding utf8 | ConvertFrom-Json)
$en = @(Get-Content -LiteralPath $English -Raw -Encoding utf8 | ConvertFrom-Json)
if ($ru.Count -ne $en.Count) { throw 'Chapter counts differ.' }

function Norm([string]$s) { $s.Trim().TrimEnd('.', ' ').Replace('ё','е').Replace('Ё','Е').ToLowerInvariant() }
function Literal([string]$s) { [Microsoft.CodeAnalysis.CSharp.SymbolDisplay]::FormatLiteral($s, $true) }
$byTitle = @{}
for ($i=0; $i -lt $ru.Count; $i++) {
    if ($byTitle.ContainsKey((Norm $ru[$i].Title))) { throw "Duplicate title: $($ru[$i].Title)" }
    $byTitle[(Norm $ru[$i].Title)] = $i
    if ($ru[$i].Body.Count -ne $en[$i].Body.Count) { throw "Paragraph counts differ: $i" }
    if (!$en[$i].Title -or @($en[$i].Body | Where-Object { !$_ }).Count) { throw "Missing translation: $i" }
}

# Старые темы окон остаются действующими после объединения и переименования глав.
$migration = @{
    'Контрагенты «свои» и «чужие»'='Свойства субъектов'
    'Субъекты «свои» и «чужие»'='Свойства субъектов'
    'Субъекты «свои», «чужие» и работники'='Свойства субъектов'
    'Выбор контрагента'='Свойства субъектов'; 'Выбор субъекта'='Свойства субъектов'
    'Справочники'='Свойства'; 'Коэффициенты'='Цены и коэффициенты'
    'Действия с объектами'='Объекты и действия с ними'; 'Операции с объектами'='Объекты и действия с ними'
    'Операции'='Операции Системы'; 'Текущие операции'='Операции Системы'; 'Все операции'='Операции Системы'
    'Операции (отчет)'='Операции Системы'; 'Тип операции (кем выполнена)'='Кем выполнена операция'
    'Планирование не обязательств'='Работа с плановыми объектами'
    'Работа с обязательствами'='Работа с плановыми объектами'
    'Работа с необязательствами'='Работа с плановыми объектами'
    'Окно выбора в Действиях'='Объекты и действия с ними'; 'Окно выбора в Операциях'='Объекты и действия с ними'
    'Окно выбора в Отчётах'='Объекты и действия с ними'
    'Принять'='Разделить'; 'Добавить'='Разделить'; 'Получить'='Разделить'; 'Передать/Получить'='Разделить'
    'Отправить'='Соединить'
    'Собрать'='Соединить'; 'Собрать в целое'='Соединить'; 'Сплавить'='Соединить'; 'Сплавить/Смешать'='Соединить'
    'Расплавить/Смешать'='Соединить'; 'Смешать'='Соединить'
    'Разрезать'='Разделить'; 'Разрезать на части'='Разделить'; 'Разделить по количеству'='Разделить'
    'Разобрать'='Разделить'; 'Разобрать/Вынуть'='Разделить'; 'Разложить'='Разделить'; 'Разложить на вещества'='Разделить'
    'Расплавить'='Изменить'; 'Актуализировать'='Изменить'; 'Выполнить работу'='Изменить'; 'Переместить'='Изменить'
    'Удалить'='Соединить'; 'Передать'='Соединить'; 'Потребить'='Соединить'; 'Выплатить зарплату'='Соединить'
    'Обменять'='Обмен'; 'Одолжить'='Обмен'; 'Дать в долг'='Обмен'; 'Взять в долг'='Обмен'
    'Одобрить/Отклонить'='Извещения'; 'Документы'='Извещения'; 'Извещение'='Извещения'
    'Синхронизация учёта с контрагентами'='Извещения'
    'Обмен извещениями с «чужими»'='Извещения'
    'Текущие объекты'='Объекты и действия с ними'; 'Все объекты'='Объекты и действия с ними'
    'Плановые объекты'='Фактические и плановые объекты и операции'
    'Плановые объекты (отчет)'='Фактические и плановые объекты и операции'
    'Справочник объектов'='Свойства объектов'; 'Справочник субъектов'='Свойства субъектов'
    'Справочник фаз'='Свойства фаз'; 'Справочник операций'='Свойства операций'
    'Войти в Систему'='О программе'
}
$migrated = @{}
foreach ($key in $migration.Keys) { $migrated[(Norm $key)] = $migration[$key] }
function Target([string]$name) {
    $key = Norm $name
    if ($byTitle.ContainsKey($key)) { return $ru[$byTitle[$key]].Title }
    if ($migrated.ContainsKey($key)) { return $migrated[$key] }
    return $null
}
$aliases = @{}
foreach ($key in $migration.Keys) { $aliases[(Norm $key)] = $migration[$key] }
# Сохраняем дополнительные прежние синонимы и английские ключи; текущие заголовки приоритетны.
foreach ($match in [regex]::Matches($oldCode, '\["([^"\r\n]+)"\]\s*=\s*"([^"\r\n]+)"')) {
    $key = Norm $match.Groups[1].Value
    if (!$aliases.ContainsKey($key)) {
        $target = Target $match.Groups[2].Value
        if ($target) { $aliases[$key] = $target }
    }
}
function OldKeys([string]$path) {
    $syntax = [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText([IO.File]::ReadAllText($path)).GetRoot()
    $field = $syntax.DescendantNodes() | Where-Object { $_ -is [Microsoft.CodeAnalysis.CSharp.Syntax.VariableDeclaratorSyntax] -and $_.Identifier.ValueText -eq 'Keys' } | Select-Object -First 1
    @($field.Initializer.Value.Expressions | ForEach-Object { $_.Token.ValueText })
}
$oldRuKeys = @(OldKeys $ruPath)
$oldEnKeys = @(OldKeys $enPath)
for ($i=0; $i -lt $oldRuKeys.Count; $i++) {
    $target = Target $oldRuKeys[$i]
    if ($target) {
        if (!$aliases.ContainsKey((Norm $oldRuKeys[$i]))) { $aliases[(Norm $oldRuKeys[$i])] = $target }
        if ($i -lt $oldEnKeys.Count -and !$aliases.ContainsKey((Norm $oldEnKeys[$i]))) { $aliases[(Norm $oldEnKeys[$i])] = $target }
    }
}
foreach ($title in $en.Title) { $aliases.Remove((Norm $title)) }
function Resolve([string]$name) {
    $target = Target $name
    if (!$target -and $aliases.ContainsKey((Norm $name))) { $target = $aliases[(Norm $name)] }
    if (!$target) { throw "Broken reference: $name" }
    return $byTitle[(Norm $target)]
}
for ($i=0; $i -lt $ru.Count; $i++) {
    $targets = @($ru[$i].SeeAlso | ForEach-Object { Resolve $_ } | Select-Object -Unique)
    $ru[$i].SeeAlso = @($targets | ForEach-Object { $ru[$_].Title })
    $en[$i].SeeAlso = @($targets | ForEach-Object { $en[$_].Title })
}

function Articles($items, [string]$name) {
    $lines = [Collections.Generic.List[string]]::new()
    $lines.Add("    public static readonly IReadOnlyList<HelpArticle> $name = new HelpArticle[]")
    $lines.Add('    {')
    foreach ($a in $items) {
        $lines.Add('        new HelpArticle(')
        $lines.Add('            ' + (Literal $a.Title) + ',')
        foreach ($property in @('Body','SeeAlso')) {
            $values = @($a.$property)
            if ($values.Count -eq 0) { throw "Empty array: $($a.Title) $property" }
            $lines.Add('            new[]')
            $lines.Add('            {')
            foreach ($p in $values) { $lines.Add('                ' + (Literal $p) + ',') }
            $lines.Add($(if ($property -eq 'Body') { '            },' } else { '            }),'}))
        }
    }
    $lines.Add('    };')
    return $lines -join "`r`n"
}
function Keys($items, [string]$access) {
    "    $access static readonly string[] Keys =`r`n    {`r`n" + (($items | ForEach-Object { '        ' + (Literal $_.Title) + ',' }) -join "`r`n") + "`r`n    };"
}
$tail = $oldCode.Substring($oldCode.IndexOf('    private static string Norm('))
$tail = $tail.Replace('Norm("Окно выбора в Действиях")','Norm("Объекты и действия с ними")')
$aliasCode = '    private static readonly Dictionary<string, string> Alias = new(StringComparer.OrdinalIgnoreCase)' + "`r`n    {`r`n" +
    (($aliases.Keys | Sort-Object | ForEach-Object { '        [' + (Literal $_) + '] = ' + (Literal $aliases[$_]) + ',' }) -join "`r`n") + "`r`n    };"
$code = @'
namespace AL.ViewModels;

/// <summary>Глава Помощи: заголовок, абзацы с разметкой полужирного и ссылки «См. также».</summary>
public sealed record HelpArticle(string Title, IReadOnlyList<string> Body, IReadOnlyList<string> SeeAlso);

/// <summary>
/// Помощь из «Помощь AL новая.odt», редакция 01.11.2026 (исходник: docs/Help.odt).
/// Сохранены главы, абзацы и полужирное начертание (U+0001/U+0002). Исправления описаны в docs/help-update-*.md.
/// Английский каталог идёт глава в главу: язык меняет текст, но не номер главы.
/// Прежние темы окон разрешаются через Alias; ссылки «См. также» приведены к новым заголовкам.
/// Импорт ODT: tools/help/import-odt.ps1; генерация из согласованных JSON: tools/help/update-catalogs.ps1.
/// </summary>
public static class HelpCatalog
{
'@
$code += "`r`n" + (Articles $ru 'Ru') + "`r`n`r`n" + (Keys $ru 'private') + "`r`n`r`n" + $aliasCode + "`r`n`r`n" + $tail
$code = $code.Replace('редакция 01.11.2026', "редакция $revisionText")
$englishCode = "namespace AL.ViewModels;`r`n`r`n/// <summary>English Help, revision 01.11.2026. Chapters and paragraphs correspond to HelpCatalog.Ru.</summary>`r`npublic static class HelpCatalogEn`r`n{`r`n" +
    (Articles $en 'Articles') + "`r`n`r`n" + (Keys $en 'public') + "`r`n}`r`n"
$englishCode = $englishCode.Replace('revision 01.11.2026', "revision $revisionText")
[IO.File]::WriteAllText($ruPath, $code, [Text.UTF8Encoding]::new($true))
[IO.File]::WriteAllText($enPath, $englishCode, [Text.UTF8Encoding]::new($true))
"Generated $($ru.Count) chapters in each language; $($aliases.Count) aliases."
