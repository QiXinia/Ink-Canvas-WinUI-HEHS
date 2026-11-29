param(
    [Parameter(Mandatory)][string[]]$Path,
    [Parameter(Mandatory)][ValidateSet('x64', 'arm64')][string]$Architecture
)

$expected = if ($Architecture -eq 'arm64') { 0xaa64 } else { 0x8664 }
foreach ($file in $Path) {
    $reader = [IO.BinaryReader]::new([IO.File]::OpenRead($file))
    try {
        if ($reader.ReadUInt16() -ne 0x5a4d) { throw "Missing DOS header: $file" }
        $reader.BaseStream.Position = 0x3c
        $reader.BaseStream.Position = $reader.ReadUInt32()
        if ($reader.ReadUInt32() -ne 0x4550 -or $reader.ReadUInt16() -ne $expected) {
            throw "Expected a $Architecture PE binary: $file"
        }
    }
    finally { $reader.Dispose() }
}
