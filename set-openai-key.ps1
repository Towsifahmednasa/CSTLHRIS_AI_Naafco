# Writes the OpenAI key to appsettings.Local.json: the one in openai-key.local.txt beside this file, or else one typed here.
# Everything else in the settings stays. The key is never shown, nor written to the result file.
$ErrorActionPreference = 'Stop'

function Show-Result([bool]$ok, [string]$english, [string]$bangla) {
    [IO.File]::WriteAllText((Join-Path $PSScriptRoot 'openai-key-result.local.txt'), $english)
    Write-Host $english -ForegroundColor $(if ($ok) { 'Green' } else { 'Red' })
    # 4096 keeps the box above other windows.
    $icon = if ($ok) { 64 } else { 16 }
    try { [void](New-Object -ComObject WScript.Shell).Popup("$bangla`n`n$english", 0, 'HRMS', $icon + 4096) } catch { }
}

try {
    $path = Join-Path $PSScriptRoot 'src/Host/Hrms.WebApi/appsettings.Local.json'
    $file = Join-Path $PSScriptRoot 'openai-key.local.txt'
    if (Test-Path $file) { $key = [IO.File]::ReadAllText($file).Trim() }
    else {
        $typed = Read-Host 'Paste the OpenAI key (right-click pastes) and press Enter' -AsSecureString
        $key = (New-Object System.Net.NetworkCredential('', $typed)).Password.Trim()
    }
    if ($key -notmatch '^sk-[A-Za-z0-9_-]{20,}$') {
        Show-Result $false 'This does not look like an OpenAI key. It begins with sk- . Nothing was changed.' 'এটা OpenAI key মনে হচ্ছে না। ফাইলে শুধু key থাকবে, যা sk- দিয়ে শুরু হয়। কিছু বদলানো হয়নি।'
        exit 1
    }

    $settings = New-Object PSObject
    if (Test-Path $path) { $settings = [IO.File]::ReadAllText($path) | ConvertFrom-Json }
    if (-not $settings.PSObject.Properties['Assistant']) { $settings | Add-Member Assistant (New-Object PSObject) }
    $assistant = $settings.Assistant
    $assistant | Add-Member ApiKey $key -Force
    # Only where nothing was chosen yet.
    $start = [ordered]@{ Model = 'gpt-6.1-terra'; Effort = 'Low'; EmbeddingModel = 'text-embedding-3-large' }
    foreach ($name in $start.Keys) {
        if (-not $assistant.PSObject.Properties[$name] -or -not $assistant.$name) { $assistant | Add-Member $name $start[$name] -Force }
    }
    # Written beside it first, so that a fault cannot leave half a file.
    $new = "$path.new"
    [IO.File]::WriteAllText($new, ($settings | ConvertTo-Json -Depth 32), (New-Object Text.UTF8Encoding $false))
    Move-Item $new $path -Force
    Show-Result $true 'Saved. It works after the HRMS is started again.' 'Key বসে গেছে। HRMS আবার চালু হলে কাজ করবে।'
}
catch {
    # The message itself could quote the settings, so only its kind and place are told.
    Show-Result $false "Not saved: $($_.Exception.GetType().Name), line $($_.InvocationInfo.ScriptLineNumber)." 'Key বসানো যায়নি।'
    exit 1
}
