param([Parameter(Mandatory)][string]$Path, [Parameter(Mandatory)][string]$Output)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$textNs = 'urn:oasis:names:tc:opendocument:xmlns:text:1.0'
$styleNs = 'urn:oasis:names:tc:opendocument:xmlns:style:1.0'
$foNs = 'urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0'
$styles = @{}
$zip = [IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $Path))
try {
    foreach ($part in @('styles.xml', 'content.xml')) {
        $reader = [IO.StreamReader]::new($zip.GetEntry($part).Open())
        try {
            $xml = [Xml.XmlDocument]::new()
            $xml.PreserveWhitespace = $true
            $xml.LoadXml($reader.ReadToEnd())
        } finally { $reader.Dispose() }
        $ns = [Xml.XmlNamespaceManager]::new($xml.NameTable)
        $ns.AddNamespace('style', $styleNs)
        foreach ($style in $xml.SelectNodes('//style:style', $ns)) {
            $styles[$style.GetAttribute('name', $styleNs)] = $style
        }
        if ($part -eq 'content.xml') { $content = $xml }
    }
} finally { $zip.Dispose() }

function Is-Bold([string]$name, [bool]$inherited) {
    if (!$name -or !$styles.ContainsKey($name)) { return $inherited }
    $style = $styles[$name]
    foreach ($prop in $style.ChildNodes) {
        if ($prop.LocalName -eq 'text-properties') {
            $weight = $prop.GetAttribute('font-weight', $foNs)
            if ($weight) { return $weight -eq 'bold' -or $weight -eq '700' }
        }
    }
    return Is-Bold $style.GetAttribute('parent-style-name', $styleNs) $inherited
}

function Read-Text($node, [bool]$bold) {
    if ($node.NodeType -in @('Text', 'SignificantWhitespace', 'Whitespace')) {
        if ($bold) { return [string][char]1 + $node.Value + [char]2 }
        return $node.Value
    }
    if ($node.NamespaceURI -eq $textNs) {
        switch ($node.LocalName) {
            's' { $count = $node.GetAttribute('c', $textNs); if (!$count) { $count = 1 }; return ' ' * [int]$count }
            'tab' { return "`t" }
            'line-break' { return "`n" }
        }
    }
    $bold = Is-Bold $node.GetAttribute('style-name', $textNs) $bold
    $result = [Text.StringBuilder]::new()
    foreach ($child in $node.ChildNodes) { [void]$result.Append((Read-Text $child $bold)) }
    return $result.ToString()
}

$ns = [Xml.XmlNamespaceManager]::new($content.NameTable)
$ns.AddNamespace('text', $textNs)
$articles = [Collections.Generic.List[object]]::new()
$article = $null
$seeAlso = $false
foreach ($node in $content.SelectNodes('//text:h | //text:p', $ns)) {
    $text = (Read-Text $node $false).Replace(([string][char]2 + [char]1), '').Trim()
    $plain = $text.Replace([string][char]1, '').Replace([string][char]2, '').Trim()
    if (!$plain) { continue }
    if ($node.LocalName -eq 'h') {
        $article = [ordered]@{ Title = $plain; Body = [Collections.Generic.List[string]]::new(); SeeAlso = [Collections.Generic.List[string]]::new() }
        $articles.Add($article)
        $seeAlso = $false
    } elseif ($plain -match '^См\.\s*также\s*:?$') {
        $seeAlso = $true
    } elseif ($article) {
        if ($seeAlso) { $article.SeeAlso.Add($plain) } else { $article.Body.Add($text) }
    }
}
[IO.File]::WriteAllText($Output, (ConvertTo-Json -InputObject @($articles.ToArray()) -Depth 8), [Text.UTF8Encoding]::new($false))
"Imported $($articles.Count) chapters."
