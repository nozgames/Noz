# The first message of an MCP client answered before there is a build: it waits half a minute for that answer,
# and the first build of the art tool takes longer. Reads that one line and not a byte more: art.exe reads on
# from the same input. The same words as Mcp.cs.
$in = [Console]::OpenStandardInput()
$bytes = New-Object System.Collections.Generic.List[byte]
while (($b = $in.ReadByte()) -ge 0 -and $b -ne 10) { $bytes.Add([byte]$b) }
$utf8 = New-Object System.Text.UTF8Encoding($false)
$message = $utf8.GetString($bytes.ToArray()) | ConvertFrom-Json
if ($message.method -ne 'initialize') { exit 1 }
$version = if ($message.params.protocolVersion) { $message.params.protocolVersion } else { '2025-06-18' }
$answer = [ordered]@{ jsonrpc = '2.0'; id = $message.id; result = [ordered]@{
    protocolVersion = $version
    capabilities = @{ tools = @{} }
    serverInfo = @{ name = 'art'; version = '1' }
    instructions = 'Look at, check, compare and edit this game''s .mesh files as the game draws them. Begin a work with the page of its kind, `guide character`, `guide clean` or `guide clip`, then `brief`; `guide` alone lists all.' } }
$line = $utf8.GetBytes(($answer | ConvertTo-Json -Depth 6 -Compress) + "`n")
$out = [Console]::OpenStandardOutput()
$out.Write($line, 0, $line.Length)
$out.Flush()
