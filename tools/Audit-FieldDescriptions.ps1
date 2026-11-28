param(
    [Parameter(Mandatory = $true)][string[]]$DatabasePath,
    [Parameter(Mandatory = $true)][string]$OutputPath
)

$ErrorActionPreference = 'Stop'
$engine = New-Object -ComObject DAO.DBEngine.120
$results = @()
try {
    foreach ($path in $DatabasePath) {
        $resolved = (Resolve-Path -LiteralPath $path).Path
        # Shared access, ReadOnly = true. No changes to data, schema or properties.
        $database = $engine.OpenDatabase($resolved, $false, $true)
        try {
            $tables = @()
            foreach ($table in $database.TableDefs) {
                if ($table.Name.StartsWith('MSys', [StringComparison]::OrdinalIgnoreCase) -or
                    $table.Name.StartsWith('~') -or ([long]$table.Attributes -band 0x80000000L) -ne 0) { continue }
                $fields = @()
                foreach ($field in $table.Fields) {
                    $description = $null
                    # The Description property can be absent, rather than an empty string.
                    foreach ($property in $field.Properties) {
                        if ($property.Name -eq 'Description') {
                            $description = [string]$property.Value
                            break
                        }
                    }
                    $fields += [pscustomobject]@{
                        Name = [string]$field.Name
                        Type = [int]$field.Type
                        Description = $description
                        HasDescription = -not [string]::IsNullOrWhiteSpace($description)
                    }
                }
                $tables += [pscustomobject]@{ Name = [string]$table.Name; Fields = @($fields) }
            }
            $all = @($tables | ForEach-Object { $_.Fields })
            $results += [pscustomobject]@{
                Path = $resolved
                TableCount = $tables.Count
                FieldCount = $all.Count
                WithDescription = @($all | Where-Object HasDescription).Count
                WithoutDescription = @($all | Where-Object { -not $_.HasDescription }).Count
                Tables = @($tables | Sort-Object Name)
            }
        }
        finally {
            $database.Close()
            [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($database)
        }
    }
}
finally {
    [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($engine)
}

$report = [pscustomobject]@{ CheckedAt = [DateTimeOffset]::Now.ToString('o'); ReadOnly = $true; Databases = @($results) }
$report | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath $OutputPath -Encoding utf8
$results | Select-Object Path, TableCount, FieldCount, WithDescription, WithoutDescription | Format-Table -AutoSize
