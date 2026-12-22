# Descarga UNA vez el modelo de voz grande (Whisper large-v3-turbo, 574 MB) desde
# el repositorio oficial de whisper.cpp y comprueba que llego intacto.
# Para volver al modelo rapido, borra la carpeta Motor\modelo-preciso.
$ErrorActionPreference = "Stop"
$url = "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-large-v3-turbo-q5_0.bin"
$sha1 = "E050F7970618A659205450AD97EB95A18D69C9EE"
$carpeta = Join-Path $PSScriptRoot "Motor\modelo-preciso"
$final = Join-Path $carpeta "ez-modelo.001"
$parcial = Join-Path $carpeta "descarga.parcial"

New-Item -ItemType Directory -Force -Path $carpeta | Out-Null
if (Test-Path -LiteralPath $final) {
    Write-Host "El modelo preciso ya estaba instalado."
    exit 0
}

Write-Host "Descargando el modelo preciso (574 MB). Si se corta, vuelve a ejecutarlo y continua."
& curl.exe -L --fail --retry 5 -C - -o $parcial $url
if ($LASTEXITCODE -ne 0) {
    Write-Host "La descarga no termino (codigo $LASTEXITCODE). Revisa tu internet y vuelve a intentarlo."
    exit 1
}

Write-Host "Comprobando el archivo..."
if ((Get-FileHash -LiteralPath $parcial -Algorithm SHA1).Hash -ne $sha1) {
    Remove-Item -LiteralPath $parcial -Force
    Write-Host "El archivo llego danado y se borro. Vuelve a intentarlo."
    exit 1
}

Move-Item -LiteralPath $parcial -Destination $final
Write-Host "Listo: la app ya usara el modelo preciso."
exit 0
