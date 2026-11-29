$ErrorActionPreference = 'Stop'
$ffmpeg = 'D:\ffmpeg\bin\ffmpeg.exe'
$out = 'D:\Users\HUAWEI\Desktop\03_Code\system_service_manager\temp\promo'
Set-Location $out

# Scene order, frame count @60fps, and zoom increment per frame.
$scenes = @(
  @{ id='s-hook';       frames=240; zr=0.00010 },
  @{ id='s-friction';   frames=300; zr=0.00010 },
  @{ id='s-turn';       frames=300; zr=0.00014 },
  @{ id='s-status';     frames=300; zr=0.00010 },
  @{ id='s-actions';    frames=300; zr=0.00010 },
  @{ id='s-preview';    frames=240; zr=0.00010 },
  @{ id='s-protect';    frames=300; zr=0.00014 },
  @{ id='s-add';        frames=300; zr=0.00014 },
  @{ id='s-host';       frames=240; zr=0.00014 },
  @{ id='s-theme';      frames=240; zr=0.00010 },
  @{ id='s-bilingual';  frames=240; zr=0.00014 },
  @{ id='s-honest';     frames=300; zr=0.00010 },
  @{ id='s-outro';      frames=300; zr=0.00010 }
)
$overlap = 0.5
$zmax = 1.12

$inputs = @()
$zoompan = @()
for ($i = 0; $i -lt $scenes.Count; $i++) {
  $s = $scenes[$i]
  $inputs += @('-i', "poster-$($s.id).png")
  $zp = "scale=1920:1080,zoompan=z='min(zoom+$($s.zr),$zmax)':x='iw/2-(iw/zoom/2)':y='ih/2-(ih/zoom/2)':d=$($s.frames):s=1920x1080:fps=60,format=yuv420p"
  $zoompan += "[$($i):v]$zp[v$i];"
}

$durations = @()
foreach ($s in $scenes) { $durations += [math]::Round($s.frames / 60, 2) }

$offsets = @()
$cur = $durations[0] - $overlap
for ($i = 1; $i -lt $scenes.Count; $i++) {
  $offsets += [math]::Round($cur, 2)
  $cur = $cur + ($durations[$i] - $overlap)
}
$total = [math]::Round($offsets[$offsets.Count - 1] + $durations[$durations.Count - 1], 2)

$xparts = @("[v0][v1]xfade=transition=fade:duration=${overlap}:offset=$($offsets[0])[x1];")
for ($i = 1; $i -lt $scenes.Count - 1; $i++) {
  $src = "[x$i]"
  $nxt = "[v$($i+1)]"
  $dst = "[x$($i+1)]"
  $xparts += "${src}${nxt}xfade=transition=fade:duration=${overlap}:offset=$($offsets[$i])${dst};"
}
$last = $scenes.Count - 1
$xparts += "[x$last]vignette=angle=PI/5,setsar=1[vout];"

$n = $scenes.Count
$fc = ($zoompan -join '') + ($xparts -join '') +
  "[$($n):a][$($n+1):a][$($n+2):a]amix=inputs=3:normalize=0,lowpass=f=420,tremolo=f=0.10:d=0.4,volume=0.12,afade=t=in:st=0:d=2,afade=t=out:st=$($total-3):d=3[aout]"

$audioArgs = @(
  '-f','lavfi','-i',"sine=frequency=110:sample_rate=48000:duration=$total",
  '-f','lavfi','-i',"sine=frequency=164.81:sample_rate=48000:duration=$total",
  '-f','lavfi','-i',"sine=frequency=220:sample_rate=48000:duration=$total"
)

$fc | Set-Content -LiteralPath 'filtergraph.txt' -Encoding utf8

& $ffmpeg -hide_banner -loglevel warning -y `
  @inputs @audioArgs `
  -filter_complex $fc `
  -map '[vout]' -map '[aout]' `
  -c:v libx264 -preset slow -crf 18 -pix_fmt yuv420p -r 60 `
  -c:a aac -b:a 160k -shortest `
  'promo-1080p60.mp4'

"exit=$LASTEXITCODE total=$total"
