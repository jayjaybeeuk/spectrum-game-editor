#!/bin/bash
# Checks the built engine on a simulated 48K and 128K: tape loading, tearing, colours,
# sprites at every height, interrupt safety, and that the checker still notices a deliberately broken engine.
# Needs: python3 -m venv .toolchain/py && .toolchain/py/bin/pip install skoolkit pillow
cd "$(dirname "$0")/.." && . ./env.sh
PY=.toolchain/py/bin; ASM=$PWD/.toolchain/sjasmplus-src/sjasmplus
ROOM=tests/data/stress-room.json; B=build/stress          # dense scenery, no sprites
CAST=tests/data/stress-sprites.json; C=build/sprites       # the same with solid noise sprites
GAME=samples/test-room.json; G=build                       # the demo level
MAZE=tests/data/physics-maze.json; Z=build/maze            # random terrain for the player's movement
OUT=$(mktemp -d)
dotnet build src/Studio.Cli -v q >/dev/null || exit 1
# The editor's tests, one of which makes a level with the mouse for the engine to play below.
MADE=$PWD/build/studio-level.json; D=build/made
mkdir -p build
STUDIO_LEVEL=$MADE dotnet test tests/Studio.Tests -v q >"$OUT/tests" 2>&1 && echo "ok    editor-tests" || { echo "WRONG editor-tests"; tail -20 "$OUT/tests"; exit 1; }
STUDIO=src/Studio.Cli/bin/Debug/net10.0/Studio.Cli
$STUDIO build $ROOM $B && $STUDIO build $CAST $C && $STUDIO build $GAME $G && $STUDIO build $MAZE $Z && $STUDIO build $MADE $D || exit 1
load() { # folder, tape, snapshot, options
  local d=$1 t=$2 z=$3; shift 3
  $PY/tap2sna.py "$@" --start 0x$(sed -n 's/^loaded: EQU 0x0*//p' $d/game.sym) $d/$t $d/$z.z80 >/dev/null 2>&1; }
for d in $B $C $G; do load $d game.tap tap48 & load $d game.tap tap128 -c machine=128 & done
load $B game.tzx tzx48 & wait
expect() { # wanted exit code, label, command...
  local want=$1 label=$2; shift 2; "$@" >"$OUT/$label" 2>&1; local got=$?
  # A crash in the checker also exits 1, so a caught fault must actually be reported.
  if [ $want = 1 ] && ! grep -qE "FAIL|[1-9][0-9]* damaged" "$OUT/$label"; then got=crash; fi
  if [ $got = $want ]; then echo "ok    $label"; else echo "WRONG $label"; tail -5 "$OUT/$label"; fi | tee "$OUT/$label.result"; }
broken() { # label, perl edit
  local d=build/broken-$1; mkdir -p $d; cp $C/*.bin $C/*.inc engine/*.asm $d; [ -n "$3" ] && cp $3/*.bin $3/*.inc $d
  perl -0pi -e "$2" $d/{main,sprites,player,combat,game,sound,output}.asm
  if [ "$(cat engine/{main,sprites,player,combat,game,sound,output}.asm | cksum)" = "$(cat $d/{main,sprites,player,combat,game,sound,output}.asm | cksum)" ]; then echo "WRONG broken-$1 edit no longer applies" | tee "$OUT/broken-$1.result"; return; fi
  (cd $d && "$ASM" --nologo --msg=err --sym=game.sym main.asm)
  case $1 in
    isr) expect 1 broken-isr $PY/python tools/verify_interrupts.py $d/game.sym $d/game.sna 7;;
    isr-data) expect 1 broken-isr-data $PY/python tools/verify_interrupts.py $d/game.sym $d/game.sna sprites 1/8;;
    top-colours) load $d game.tap tap128 -c machine=128
      expect 1 broken-$1 $PY/python tools/verify_scroll.py $GAME $d/game.sym $d/tap128.z80 --route "$OUT/route.txt" --steps 200;;
    hit-*) expect 1 broken-$1 $PY/python tools/verify_player.py $GAME $d/game.sym $d/game.sna random 1 3000;;
    ay-*) load $d game.tap tap128 -c machine=128
      expect 1 broken-$1 $PY/python tools/verify_sound.py $GAME $d/game.sym $d/tap128.z80 game "$OUT/fight.txt";;
    beep-*) load $d game.tap tap48; expect 1 broken-$1 $PY/python tools/verify_sound.py $GAME $d/game.sym $d/tap48.z80 title;;
    show-*) expect 1 broken-$1 $PY/python tools/verify_scroll.py $GAME $d/game.sym $d/game.sna --route "$OUT/lose.txt" --steps 200;;
    move-hazard) expect 1 broken-$1 $PY/python tools/verify_player.py $MAZE $d/game.sym $d/game.sna random 8 4000;; # one that touches fire
    move-*) expect 1 broken-$1 $PY/python tools/verify_player.py $MAZE $d/game.sym $d/game.sna random 3 4000;;
    *) expect 1 broken-$1 $PY/python tools/verify_scroll.py $CAST $d/game.sym $d/game.sna --player 86 --key P --steps 10;;
  esac; }
for m in tap48 tap128 tzx48; do
  expect 0 $m-left-edge  $PY/python tools/verify_scroll.py $ROOM $B/game.sym $B/$m.z80 --x 0 --key P --steps 30 &
  expect 0 $m-right-edge $PY/python tools/verify_scroll.py $ROOM $B/game.sym $B/$m.z80 --x 1840 --key O --steps 30 &
  expect 0 $m-stopped    $PY/python tools/verify_scroll.py $ROOM $B/game.sym $B/$m.z80 --x 1840 --key P --steps 4 &
done
wait
for m in 48 128; do
  check() { expect 0 sprites$m-$1 $PY/python tools/verify_scroll.py $CAST $C/game.sym $C/tap$m.z80 "${@:2}" & }
  check slash-floor --player 42 --floor --key S --steps 26
  check walk-floor  --player 10 --floor --key P --steps 30
  check scroll      --player 700 --floor --key P --steps 30
  check left-edge   --player 20 --key OS --steps 30
  check right-edge  --player 1990 --key P --steps 30
done
wait
# The rules against an independent model: random games, then a win, a win with fighting and a game over.
rules() { expect 0 "$1" $PY/python tools/verify_player.py "${@:2}"; }
rules level-can-be-completed $GAME $G/game.sym $G/game.sna solve "$OUT/route.txt" &
rules level-can-be-fought-through $GAME $G/game.sym $G/game.sna fight "$OUT/fight.txt" &
rules game-over $GAME $G/game.sym $G/game.sna lose "$OUT/lose.txt" &
rules mouse-made-level-can-be-completed $MADE $D/game.sym $D/game.sna solve "$OUT/made.txt" &
for n in 1 2 3 4 5 6; do rules rules-maze-$n $MAZE $Z/game.sym $Z/game.sna random $n 4000 "$OUT/maze$n.txt" & done
for n in 1 2 3 4; do rules rules-demo-$n $GAME $G/game.sym $G/game.sna random $n 3000 & done
wait
# The same games on screen, every frame.
shows() { expect 0 "$1" $PY/python tools/verify_scroll.py "${@:2}"; }
shows mouse-made-play-through $MADE $D/game.sym $D/game.sna --route "$OUT/made.txt" --steps 300 &
for m in 48 128; do
  shows play-through-$m $GAME $G/game.sym $G/tap$m.z80 --route "$OUT/route.txt" --steps 540 &
  shows fight-through-$m $GAME $G/game.sym $G/tap$m.z80 --route "$OUT/fight.txt" --steps 610 &
  shows game-over-$m $GAME $G/game.sym $G/tap$m.z80 --route "$OUT/lose.txt" --steps 460 &
done
for n in 3 4; do shows random-game-$n $MAZE $Z/game.sym $Z/game.sna --route "$OUT/maze$n.txt" --steps 700 & done
wait
# What is heard: every frame of the chip's registers, and the beeper's pitch and timing.
sounds() { expect 0 "$1" $PY/python tools/verify_sound.py "${@:2}" & }
for m in 48 128; do
  sounds title-music-$m $GAME $G/game.sym $G/tap$m.z80 title
  sounds sound-of-winning-$m $GAME $G/game.sym $G/tap$m.z80 game "$OUT/fight.txt"
  sounds sound-of-losing-$m $GAME $G/game.sym $G/tap$m.z80 game "$OUT/lose.txt"
done
for m in 48 128; do sounds title-waits-$m $GAME $G/game.sym $G/tap$m.z80 start; done
(mkdir -p build/bad-tape; cp $G/game.sym $G/game.tap build/bad-tape
  $PY/python - build/bad-tape/game.tap <<'P'
import sys
d = bytearray(open(sys.argv[1], "rb").read())
d[-6000] ^= 0x55                            # inside the title music, the last block but one
open(sys.argv[1], "wb").write(d)
P
  load build/bad-tape game.tap tap128 -c machine=128
  expect 0 damaged-music-is-skipped $PY/python tools/verify_sound.py $GAME build/bad-tape/game.sym build/bad-tape/tap128.z80 silent) &
sounds every-register-title $CAST $C/game.sym $C/tap128.z80 title
sounds every-register-game $CAST $C/game.sym $C/tap128.z80 game "$OUT/lose.txt"
wait
for r in 0 7 13; do expect 0 interrupts-row-$r $PY/python tools/verify_interrupts.py $B/game.sym $B/game.sna $r & done
for i in 1 2 3 4; do
  expect 0 interrupts-sprites-$i $PY/python tools/verify_interrupts.py $C/game.sym $C/game.sna sprites $i/4 &
  expect 0 interrupts-music-$i $PY/python tools/verify_interrupts.py $C/game.sym $C/game.sna sprites $i/4 ay &
done
wait
broken early 's/BEAM_WAIT   EQU 195/BEAM_WAIT EQU 15/' &
broken late 's/BEAM_WAIT   EQU 195/BEAM_WAIT EQU 1150/' &
broken shift 's/add a, a\n    add a, a                    ; \(x/add a, a\n    nop ; (x/' &
broken colours 's/ld \(colours_due\), a/nop/' &
broken mask 's/and e\n            or d/or d\n            nop/' &
broken order 's/djnz .sprite\n    jr .hook/jr .hook/' &
broken top-colours 's/COLOUR_DELAY EQU 2/COLOUR_DELAY EQU 0/' $G &
broken move-width 's/BODY_RIGHT  EQU 17/BODY_RIGHT EQU 15/' $Z &
broken move-jump 's/DB -6, -6, -5/DB -6, -6, -6/' $Z &
broken move-ladder 's/    cpl\n    and IS_LADDER\n/    and IS_LADDER\n/' $Z &
broken hit-edge 's/jr z, .none  /ret z  /' $G &
broken move-hazard 's/HAZARD_DAMAGE   EQU 2/HAZARD_DAMAGE EQU 1/' $Z &
broken hit-twice 's/HIT_STEPS   EQU 16/HIT_STEPS EQU 4/' $G &
broken move-crumble 's/CRUMBLE_STEPS       EQU 12/CRUMBLE_STEPS EQU 13/' $Z &
broken move-restore 's/    dec c\n    ld a, d\n    ld \(bc\), a\n/    dec c\n/' $Z &
broken ay-order 's/xor 16                      ; the other/nop ; the other/' $G &
broken ay-effect 's/and 0b11011011/and 0b11111111/' $G &
broken ay-repeat 's/    ld hl, \(repeat_return\)\n/    nop\n/' $G &
broken beep-pitch 's/    ld a, \(\.loop\)  /    nop  /' $G &
broken move-sound 's/    ld a, SFX_CRUMBLE\n/    ld a, SFX_JUMP\n/' $Z &
broken show-blink 's/    ret m  /    nop  /' $G &
broken show-score 's/TEXT_LEFT \+ 10/TEXT_LEFT + 9/' $G &
wait
broken isr 's/ld hl, 0\n    jr c, .on_screen/ld hl, 257\n    jr c, .on_screen/' &
broken isr-data 's/    ld h, d\n    ld l, e\n.on_screen/.on_screen/' &
wait
# Every height, already parallel inside: these catch tearing at the top of a sprite.
sweep() { expect 0 "$1" $PY/python tools/sweep_heights.py "$1" $CAST "${@:2}"; sed 's/^/        /' "$OUT/$1"; }
sweep heights-48-slash         $C/game.sym $C/tap48.z80  --player 60 --key S
sweep heights-48-scroll        $C/game.sym $C/tap48.z80  --player 700 --key P
sweep heights-48-jump          $C/game.sym $C/tap48.z80  --player 700 --route 'QP*14 P*12 QO*14 O*12'
sweep heights-128-slash  $C/game.sym $C/tap128.z80 --player 60 --key S
sweep heights-128-scroll $C/game.sym $C/tap128.z80 --player 700 --key P
sweep heights-128-jump   $C/game.sym $C/tap128.z80 --player 700 --route 'QP*14 P*12 QO*14 O*12'
cat "$OUT/level-can-be-completed" "$OUT/level-can-be-fought-through" "$OUT/game-over" "$OUT/mouse-made-level-can-be-completed" | sed 's/^/        /'
! grep -q WRONG "$OUT"/*.result
