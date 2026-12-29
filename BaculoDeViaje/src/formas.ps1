$W=Split-Path $PSScriptRoot; $Sh="$W\mod\assets\baculoviaje\shapes"
$game="$env:APPDATA\Vintagestory\assets\survival"
$inv=[Globalization.CultureInfo]::InvariantCulture
function N($v){ ([math]::Round([double]$v,3)).ToString($inv) }
$script:seed=0
function Face($n,$t,$w,$h,$glow){ $script:seed=($script:seed*31+7)%997; $u=[math]::Floor(($script:seed%100)/100*(16-$w)*2)/2; $v=[math]::Floor(($script:seed%89)/89*(16-$h)*2)/2
  $g=if($glow){", `"glow`": $glow"}else{''}; "`"$n`": { `"texture`": `"#$t`", `"uv`": [ $(N $u), $(N $v), $(N ($u+$w)), $(N ($v+$h)) ]$g }" }
function E($name,$f,$t,$tex,$glow=0,$rot=$null,$org=$null){
  $dx=$t[0]-$f[0];$dy=$t[1]-$f[1];$dz=$t[2]-$f[2]
  $fs=@((Face north $tex $dx $dy $glow),(Face east $tex $dz $dy $glow),(Face south $tex $dx $dy $glow),(Face west $tex $dz $dy $glow),(Face up $tex $dx $dz $glow),(Face down $tex $dx $dz $glow)) -join ', '
  $r=''; if($rot){ $r="`"rotationOrigin`": [ $(N $org[0]), $(N $org[1]), $(N $org[2]) ], `"rotationX`": $(N $rot[0]), `"rotationY`": $(N $rot[1]), `"rotationZ`": $(N $rot[2]), " }
  "{ `"name`": `"$name`", `"from`": [ $(N $f[0]), $(N $f[1]), $(N $f[2]) ], `"to`": [ $(N $t[0]), $(N $t[1]), $(N $t[2]) ], $r`"faces`": { $fs } }" }
# El engrane temporal del juego, puesto de pie y centrado en un punto
function Engrane($c){
  $j=Get-Content "$game\shapes\item\gear-temporal.json" -Raw | ConvertFrom-Json; $b=$j.elements[0]
  $b.from=@(-1.5,-3.0,-0.6); $b.to=@(-0.5,3.0,0.6); $b.rotationOrigin=@(0,0,0); $b.rotationX=0; $b.rotationZ=0
  $v=$b.children | ?{ $_.name -eq 'vertical' }; $v.PSObject.Properties.Remove('children')
  $h=$b | ConvertTo-Json -Depth 12 -Compress
  "{ `"name`": `"engrane`", `"from`": [ $(N $c[0]), $(N $c[1]), $(N $c[2]) ], `"to`": [ $(N $c[0]), $(N $c[1]), $(N $c[2]) ], `"faces`": {}, `"children`": [ $h ] }" }
function Guardar($p,$tex,$els){ $tx=($tex.GetEnumerator()|%{ "`"$($_.Key)`": `"$($_.Value)`"" }) -join ', '
  [IO.File]::WriteAllText("$Sh\$p","{`n`"textureWidth`": 16, `"textureHeight`": 16,`n`"textures`": { $tx },`n`"elements`": [`n"+($els -join ",`n")+"`n]`n}") }
$T=[ordered]@{ madera='game:block/wood/debarked/aged'; laton='game:block/metal/plate/brass'; cuero='game:item/tool/shield/leather/brown'; cuerda='game:item/resource/string'; temporal='game:item/resource/temporalgear' }
$cy=0.75;$cz=7.95
function Barra($n,$x1,$x2,$g,$tex){ E $n @($x1,($cy-$g/2),($cz-$g/2)) @($x2,($cy+$g/2),($cz+$g/2)) $tex }
$e=@()
$e+=Barra 'asta1' -7.5 7 1.3 'madera'; $e+=Barra 'asta2' 7 21 1.3 'madera'
$e+=Barra 'regaton' 21 22.6 1.8 'laton'; $e+=Barra 'punta' 22.6 23.6 1.1 'laton'; $e+=Barra 'anillo1' 18.8 19.4 1.7 'laton'
$e+=Barra 'agarre' 1.5 7.5 1.6 'cuero'; $e+=Barra 'cuerda1' 1.0 1.6 1.9 'cuerda'; $e+=Barra 'cuerda2' 7.4 8 1.9 'cuerda'
$e+=Barra 'collar1' -8.4 -6.9 2.2 'laton'; $e+=Barra 'collar2' -9.8 -8.4 1.6 'laton'; $e+=Barra 'anillo2' -5.6 -5.0 1.8 'laton'
$ox=-14.6;$R=4.6
foreach($s in 1,-1){ for($i=0;$i -lt 6;$i++){ $a=$s*(9+$i*23)*[math]::PI/180; $px=$ox+$R*[math]::Cos($a);$py=$cy+$R*[math]::Sin($a); $th=1.35-0.15*$i; $l=2.05
  $e+=E "aro$s$i" @(($px-$th/2),($py-$l/2),($cz-$th/2+0.1)) @(($px+$th/2),($py+$l/2),($cz+$th/2-0.1)) 'laton' 0 @(0,0,($a*180/[math]::PI)) @($px,$py,$cz) } }
$e+=E 'eje' @(($ox+2.7),($cy-0.4),($cz-0.4)) @(($ox+4.4),($cy+0.4),($cz+0.4)) 'laton'
$e+=Engrane @($ox,$cy,$cz)
Guardar 'item\baculo.json' $T $e

$TP=[ordered]@{ piedra='game:block/stone/polishedrock/andesite-inside'; oscura='game:block/stone/polishedrock/basalt-inside'; laton='game:block/metal/plate/brass'; temporal='game:item/resource/temporalgear' }
function Piedra($activa){ $script:seed=5; $e=@(); $rt=if($activa){'temporal'}else{'oscura'}; $gl=if($activa){90}else{0}
  $e+=E 'base1' @(1,0,1) @(15,2.5,15) 'piedra'; $e+=E 'base2' @(2.5,2.5,2.5) @(13.5,4,13.5) 'piedra'
  $e+=E 'columna' @(4,4,4) @(12,11,12) 'piedra'
  $e+=E 'capitel1' @(3.2,11,3.2) @(12.8,12,12.8) 'laton'; $e+=E 'capitel2' @(2,12,2) @(14,14,14) 'piedra'
  $e+=E 'plato' @(5,14,5) @(11,14.6,11) 'laton'; $e+=E 'plato2' @(6.2,14.6,6.2) @(9.8,14.9,9.8) $rt $gl
  foreach($q in @(1.6,1.6),@(12.4,1.6),@(1.6,12.4),@(12.4,12.4)){ $x=$q[0];$z=$q[1]; $rx=if($z -lt 8){14}else{-14}; $rz=if($x -lt 8){-14}else{14}
    $e+=E 'esquina' @($x,11.6,$z) @(($x+2),14.6,($z+2)) 'laton'
    $e+=E 'garra' @(($x+0.5),14.2,($z+0.5)) @(($x+1.5),17.4,($z+1.5)) 'laton' 0 @($rx,0,$rz) @(($x+1),14.2,($z+1)) }
  # signo grabado en las cuatro caras de la columna
  $g=@(@(7.5,5,8.5,10.2),@(6,8.4,7.5,9.2),@(8.5,8.4,10,9.2),@(6,6.2,6.8,8.4),@(9.2,6.2,10,8.4))
  foreach($b in $g){ $d=0.12
    $e+=E 'signo' @($b[0],$b[1],(4-$d)) @($b[2],$b[3],4) $rt $gl; $e+=E 'signo' @($b[0],$b[1],12) @($b[2],$b[3],(12+$d)) $rt $gl
    $e+=E 'signo' @((4-$d),$b[1],$b[0]) @(4,$b[3],$b[2]) $rt $gl; $e+=E 'signo' @(12,$b[1],$b[0]) @((12+$d),$b[3],$b[2]) $rt $gl }
  # banda de laton en la base
  $e+=E 'banda' @(3.6,4,3.6) @(12.4,4.7,12.4) 'laton'
  $e }
Guardar 'block\piedra-inactiva.json' $TP (Piedra $false)
Guardar 'block\piedra-activa.json' $TP (Piedra $true)
Guardar 'block\engrane.json' $TP @(Engrane @(0,0,0))
'OK formas'
