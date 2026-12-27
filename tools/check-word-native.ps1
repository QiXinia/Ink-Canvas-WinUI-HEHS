#Requires -Version 7.0
# Create Chinese classroom fixtures and reference PDFs from desktop Word.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$cases = Join-Path $project 'artifacts/current-office-native-word'
if (Get-Process -Name WINWORD -ErrorAction SilentlyContinue) {
    throw 'An existing Word session is active. The test needs its own Word process.'
}
New-Item -Path $cases -ItemType Directory -Force | Out-Null
if ((Get-Item -LiteralPath $cases).Attributes -band [IO.FileAttributes]::ReparsePoint) {
    throw 'The Word reference directory must be a normal local directory.'
}
$word = New-Object -ComObject Word.Application
try {
    $word.Visible = $false
    $word.DisplayAlerts = 0
    $word.AutomationSecurity = 3
    $docxFormat = 12
    $docFormat = 0
    foreach ($spec in @(
        @{ Name='word-classroom.docx'; Format=$docxFormat; Title='课堂阅读记录'; HasTable=$false }
        @{ Name='word-problems.doc'; Format=$docFormat; Title='应用题练习'; HasTable=$false }
        @{ Name='word-ledger.docx'; Format=$docxFormat; Title='科学观察记录'; HasTable=$true }
        @{ Name='word-assembly.doc'; Format=$docFormat; Title='班会活动安排'; HasTable=$true }
    )) {
        $document = $word.Documents.Add()
        try {
            $setup = $document.PageSetup
            $setup.PaperSize = 7
            $setup.TopMargin = $setup.BottomMargin = 64
            $setup.LeftMargin = $setup.RightMargin = 64
            $style = $document.Styles.Item(-1)
            $style.Font.Name = 'Calibri'
            $style.Font.NameFarEast = '宋体'
            $style.Font.Size = 11
            $style.ParagraphFormat.SpaceAfter = 5
            $style.ParagraphFormat.LineSpacingRule = 0
            $tokens = @(
                '课前预习请把材料分成两个部分，圈出能够支持结论的词。'
                '小组分享时先说明操作过程，再说明记录到的现象。'
                '复核时保留原有记录，用另一种颜色标注需要再次检验的问题。'
                '按照时间顺序整理观察结果，并记录换算后的数值（cm、m 与 km）。'
            )
            $paragraphs = [System.Collections.Generic.List[string]]::new()
            $paragraphs.Add($spec.Title)
            $count = if ($spec.HasTable) { 6 } else { 36 }
            for ($n = 0; $n -lt $count; $n++) {
                $paragraphs.Add(("第 {0} 项　{1}" -f ($n + 1), $tokens[$n % $tokens.Length]))
            }
            $document.Content.Text = $paragraphs -join [char]13
            $heading = $document.Paragraphs.Item(1).Range
            $heading.Font.Size = 20
            $heading.Font.Bold = -1
            $heading.ParagraphFormat.SpaceAfter = 14
            if ($spec.Name -eq 'word-problems.doc') {
                $equation = $document.Range($document.Content.End - 1, $document.Content.End - 1)
                $equation.Text = [string][char]13 + '总长度 = 2 × (长 + 宽)'
                $equation.ParagraphFormat.SpaceBefore = 14
            }
            if ($spec.HasTable) {
                $tail = $document.Range($document.Content.End - 1, $document.Content.End - 1)
                $tail.InsertAfter([string][char]13)
                $tail = $document.Range($document.Content.End - 1, $document.Content.End - 1)
                $table = $document.Tables.Add($tail, 33, 3)
                $table.Borders.Enable = 1
                $table.AutoFitBehavior(2)
                $table.Rows.Item(1).HeadingFormat = -1
                $table.Rows.AllowBreakAcrossPages = 0
                $table.Cell(1, 1).Range.Text = '序号'
                $table.Cell(1, 2).Range.Text = '观察内容'
                $table.Cell(1, 3).Range.Text = '复核和备注'
                $table.Rows.Item(1).Range.Font.Bold = -1
                for ($row = 2; $row -le 33; $row++) {
                    $table.Cell($row, 1).Range.Text = [string]($row - 1)
                    $table.Cell($row, 2).Range.Text = $tokens[($row - 2) % $tokens.Length]
                    $table.Cell($row, 3).Range.Text = '已记录。请确认时间、位置和本次测量的条件。'
                }
            }
            $footer = $document.Sections.Item(1).Footers.Item(1)
            $footer.Range.Font.Size = 10
            $footer.PageNumbers.Add(1, $true) | Out-Null
            $source = Join-Path $cases $spec.Name
            $document.SaveAs2($source, [int]$spec.Format)
            $document.Repaginate()
            $document.ExportAsFixedFormat("$source.pdf", 17)
            Write-Host "Word reference $($spec.Name)"
        } finally {
            $document.Close(0)
        }
    }
} finally {
    if ($word.Documents.Count -eq 0) { $word.Quit(0) }
    [Runtime.InteropServices.Marshal]::FinalReleaseComObject($word) | Out-Null
}
