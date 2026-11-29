param(
    [Parameter(Mandatory)][int]$EditorProcess,
    [Parameter(Mandatory)][hashtable]$Command
)
$ErrorActionPreference = 'Stop'
$client = [IO.Pipes.NamedPipeClientStream]::new('.', "StructureMap.Live.$EditorProcess", [IO.Pipes.PipeDirection]::InOut)
try {
    $client.Connect(3000)
    $writer = [IO.BinaryWriter]::new($client, [Text.Encoding]::UTF8, $true)
    $reader = [IO.BinaryReader]::new($client, [Text.Encoding]::UTF8, $true)
    $body = [Text.Encoding]::UTF8.GetBytes(($Command | ConvertTo-Json -Depth 12 -Compress))
    if ($body.Length -gt 65536) { throw 'Command exceeds 64 KiB.' }
    $writer.Write([int]$body.Length)
    $writer.Write([byte[]]$body)
    $writer.Flush()
    $size = $reader.ReadInt32()
    if ($size -lt 1 -or $size -gt 2097152) { throw 'Invalid reply size.' }
    $result = [Text.Encoding]::UTF8.GetString($reader.ReadBytes($size)) | ConvertFrom-Json
    if (!$result.ok) { throw $result.error }
    $result.result
}
finally { $client.Dispose() }
