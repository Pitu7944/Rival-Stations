param([string]$Host2 = "127.0.0.1", [int]$Port = 27700)

function Send-Frame([System.IO.Stream]$s, [string]$json) {
    $body = [System.Text.Encoding]::UTF8.GetBytes($json)
    $len = [BitConverter]::GetBytes([UInt32]($body.Length))  # little-endian
    $s.Write($len, 0, 4); $s.Write($body, 0, $body.Length); $s.Flush()
}
function Read-Frame([System.IO.Stream]$s) {
    $lenBuf = New-Object byte[] 4
    $r = $s.Read($lenBuf, 0, 4)
    if ($r -lt 4) { return $null }
    $len = [BitConverter]::ToUInt32($lenBuf, 0)
    $body = New-Object byte[] $len
    $read = 0
    while ($read -lt $len) {
        $n = $s.Read($body, $read, $len - $read)
        if ($n -le 0) { return $null }
        $read += $n
    }
    return [System.Text.Encoding]::UTF8.GetString($body)
}

$client = New-Object System.Net.Sockets.TcpClient
$client.Connect($Host2, $Port)
$stream = $client.GetStream()
$stream.ReadTimeout = 8000
Write-Host "connected to ${Host2}:${Port}"

$hello = '{"v":1,"t":"hello","modVersion":"0.1.0","gameVersion":"0.46D","name":"TestBot","steamId":"76561190000000001","shopName":"Bot Shop","password":"","mods":[]}'
Send-Frame $stream $hello
Write-Host "sent HELLO ($($hello.Length) bytes)"

$resp = Read-Frame $stream
if ($resp) { Write-Host "RECEIVED: $resp" } else { Write-Host "no response (timeout)" }

# goodbye
Send-Frame $stream '{"v":1,"t":"bye","reason":"probe-done"}'
Start-Sleep -Milliseconds 300
$stream.Close(); $client.Close()
Write-Host "probe done"
