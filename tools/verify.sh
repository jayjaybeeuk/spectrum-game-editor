#!/bin/bash
# Checks the built engine on a simulated 48K and 128K: tape loading, tearing, colours,
# sprites at every height, interrupt safety, loading levels from good and bad tapes, and that the checker still notices a deliberately broken engine.
# Needs: python3 -m venv .toolchain/py && .toolchain/py/bin/pip install -r tools/requirements.txt
cd "$(dirname "$0")/.." && . ./env.sh
PY=.toolchain/py/bin; ASM=$PWD/.toolchain/sjasmplus-src/sjasmplus
ROOM=tests/data/stress-room.json; B=build/stress          # dense scenery, no sprites
CAST=tests/data/stress-sprites.json; C=build/sprites       # the same with solid noise sprites
GAME=samples/test-room.json; G=build                       # the demo game
MAZE=tests/data/physics-maze.json; Z=build/maze            # random terrain for the player's movement
TOP=tests/data/open-top.json; U=build/top                  # jumps over the top of the map, and a wall with no other way past
EDGE=build/edge.json; E=build/edge                         # the same, with an enemy at the left edge of level 1
K=build/boss                                               # the same, starting at the boss
OUT=$(mktemp -d)
dotnet build src/Studio.Cli -v q >/dev/null || exit 1
# The editor's tests, one of which makes a level with the mouse for the engine to play below.
MADE=$PWD/build/studio-level.json; D=build/made
mkdir -p build
STUDIO_LEVEL=$MADE dotnet test tests/Studio.Tests -v q >"$OUT/tests" 2>&1 && echo "ok    editor-tests" || { echo "WRONG editor-tests"; tail -20 "$OUT/tests"; exit 1; }
STUDIO=src/Studio.Cli/bin/Debug/net10.0/Studio.Cli
$STUDIO build $ROOM $B && $STUDIO build $CAST $C && $STUDIO build $GAME $G && $STUDIO build $GAME $K 4 && $STUDIO build $MAZE $Z && $STUDIO build $TOP $U && $STUDIO build $MADE $D || exit 1
python3 - <<'P' && $STUDIO build build/big.json build/big || exit 1
import json, random
d = json.load(open("tests/data/stress-sprites.json"))
rng = random.Random(9)
for s in d["sprites"]:
    if s["role"] == "Enemy":                # more frames of noise, so that a level's second block packs to over 8K
        s["frames"].append(s["frames"][0] | {"pixels": ["".join(rng.choice(".#o") for _ in row) for row in s["frames"][0]["pixels"]]})
        s["animations"][0]["steps"] += " 2x1"
json.dump(d, open("build/big.json", "w"))
P
python3 - <<'P' && $STUDIO build $EDGE $E || exit 1
import json
d = json.load(open("samples/test-room.json"))
d["levels"][0] |= {"start": [4, 10], "enemies": [{"sprite": 2, "column": c, "row": 10, "left": 0, "right": 0} for c in (0, 90, 100)]}
json.dump(d, open("build/edge.json", "w"))
P
# Title pictures: one that a 48K has room to keep, one that it has not, and one for a game with no player and so no title screen.
W=build/picture; mkdir -p $W-small $W-big $W-only
python3 - $W <<'P' || exit 1
import json, random, sys
rng = random.Random(5)
small = bytes([0xA5, 0x5A] + [i * 37 // 32 & 255 for i in range(2, 6144)] + [i % 7 + 1 | i // 32 % 2 * 64 for i in range(768)])
big = bytes([0xA5, 0x5A] + [rng.randrange(256) if i % 2 else 0 for i in range(2, 6144)] + [rng.randrange(128) for _ in range(768)])
for name, picture, project in ("small", small, "samples/test-room.json"), ("big", big, "samples/test-room.json"), ("only", small, "tests/data/stress-room.json"):
    open(f"{sys.argv[1]}-{name}.scr", "wb").write(picture)
    json.dump(json.load(open(project)), open(f"{sys.argv[1]}-{name}.json", "w"))
P
for w in small big only; do $STUDIO picture $W-$w.json $W-$w.scr && $STUDIO build $W-$w.json $W-$w || exit 1; done
grep -q 'PICTURE_KEPT EQU 1' $W-small/levels.inc && grep -q 'PICTURE_KEPT EQU 0' $W-big/levels.inc || { echo "WRONG the test pictures are the wrong sizes"; exit 1; }
# Run something beside the rest, without starting more at once than the computer has processors for.
MOST=$(( $(getconf _NPROCESSORS_ONLN) - 1 ))
go() { while [ "$(jobs -rp | wc -l)" -ge $MOST ]; do sleep 0.1; done; "$@" & }
route() { wc -w <"$OUT/$1.txt"; }
load() { # folder, tape, snapshot, options
  local d=$1 t=$2 z=$3; shift 3
  $PY/tap2sna.py "$@" --start 0x$(sed -n 's/^loaded: EQU 0x0*//p' $d/game.sym) $d/$t $d/$z.z80 >/dev/null 2>&1; }
for d in $B $C $G $W-small $W-big; do load $d game.tap tap48 & load $d game.tap tap128 -c machine=128 & done
load $B game.tzx tzx48 & load $G game.tzx tzx128 -c machine=128 & wait
expect() { # wanted exit code, label, command...
  local want=$1 label=$2; shift 2; "$@" >"$OUT/$label" 2>&1; local got=$?
  # A crash in the checker also exits 1, so a caught fault must actually be reported.
  if [ $want = 1 ] && ! grep -qE "FAIL|[1-9][0-9]* damaged" "$OUT/$label"; then got=crash; fi
  if [ $got = $want ]; then echo "ok    $label"; else echo "WRONG $label"; tail -5 "$OUT/$label"; fi | tee "$OUT/$label.result"; }
broken() { # label, perl edit
  local d=build/broken-$1; mkdir -p $d; cp $C/*.bin $C/*.zx0 $C/*.inc $C/game.tap engine/*.asm $d; [ -n "$3" ] && cp $3/*.bin $3/*.zx0 $3/*.inc $3/game.tap $d; [ -f "$3/picture.scr" ] && cp $3/picture.scr $d
  perl -0pi -e "$2" $d/{main,sprites,player,combat,boss,scores,controls,game,screens,sound,output,levels,picture}.asm
  if [ "$(cat engine/{main,sprites,player,combat,boss,scores,controls,game,screens,sound,output,levels,picture}.asm | cksum)" = "$(cat $d/{main,sprites,player,combat,boss,scores,controls,game,screens,sound,output,levels,picture}.asm | cksum)" ]; then echo "WRONG broken-$1 edit no longer applies" | tee "$OUT/broken-$1.result"; return; fi
  (cd $d && "$ASM" --nologo --msg=err --sym=game.sym main.asm && "$ASM" --nologo --msg=err -DMACHINE_128 main.asm)
  case $1 in
    isr) expect 1 broken-isr $PY/python tools/verify_interrupts.py $d/game.sym $d/game.sna 7;;
    isr-data) expect 1 broken-isr-data $PY/python tools/verify_interrupts.py $d/game.sym $d/game.sna sprites 1/8;;
    top-colours) expect 1 broken-$1 $PY/python tools/verify_scroll.py $GAME $d/game.sym $d/game128.sna --route "$OUT/route.txt" --steps 200;;
    over-lines) expect 1 broken-$1 $PY/python tools/verify_scroll.py $TOP $d/game.sym $d/game.sna --route "$OUT/top.txt" --steps 60;;
    over-isr) expect 1 broken-$1 $PY/python tools/verify_interrupts.py $d/game.sym $d/game.sna sprites 1/4 top;;
    over-jump) expect 1 broken-$1 $PY/python tools/verify_player.py $TOP $d/game.sym $d/game.sna top;;
    over-*) expect 1 broken-$1 $PY/python tools/verify_player.py $TOP $d/game.sym $d/game.sna random 1 4000;;
    picture-bank) expect 1 broken-$1 $PY/python tools/verify_loading.py $d 128 $G/game128.sna picture;;
    picture-*) expect 1 broken-$1 $PY/python tools/verify_loading.py $d 48 $G/game.sna picture;;
    load-*) expect 1 broken-$1 $PY/python tools/verify_loading.py $d 128 $G/tap128.z80 good;;
    hit-left) expect 1 broken-$1 $PY/python tools/verify_player.py $EDGE $d/game.sym $d/game.sna edge;;
    hit-*) expect 1 broken-$1 $PY/python tools/verify_player.py $GAME $d/game.sym $d/game.sna random 1 3000;;
    boss-*) expect 1 broken-$1 $PY/python tools/verify_player.py $GAME $d/game.sym $d/game.sna random 1 3000;;
    ay-page) expect 1 broken-$1 $PY/python tools/verify_sound.py $GAME $d/game.sym $d/game128.sna title;;
    ay-*) expect 1 broken-$1 $PY/python tools/verify_sound.py $GAME $d/game.sym $d/game128.sna game "$OUT/fight.txt";;
    beep-*) expect 1 broken-$1 $PY/python tools/verify_sound.py $GAME $d/game.sym $d/game.sna title;;
    scores-turns) expect 1 broken-$1 $PY/python tools/verify_scores.py $d/game.sym $d/game128.sna turns;;
    scores-*) expect 1 broken-$1 $PY/python tools/verify_scores.py $d/game.sym $d/game128.sna table;;
    stick-*) expect 1 broken-$1 env JOYSTICK=sinclair2 $PY/python tools/verify_player.py $GAME $d/game.sym $d/game.sna fight;;
    show-*) expect 1 broken-$1 $PY/python tools/verify_scroll.py $GAME $d/game.sym $d/game.sna --route "$OUT/lose.txt" --steps 200;;
    move-hazard) expect 1 broken-$1 $PY/python tools/verify_player.py $MAZE $d/game.sym $d/game.sna random 8 4000;; # one that touches fire
    move-*) expect 1 broken-$1 $PY/python tools/verify_player.py $MAZE $d/game.sym $d/game.sna random 3 4000;;
    *) expect 1 broken-$1 $PY/python tools/verify_scroll.py $CAST $d/game.sym $d/game.sna --player 86 --key P --steps 10;;
  esac; }
for m in tap48 tap128 tzx48; do
  go expect 0 $m-left-edge  $PY/python tools/verify_scroll.py $ROOM $B/game.sym $B/$m.z80 --x 0 --key P --steps 30
  go expect 0 $m-right-edge $PY/python tools/verify_scroll.py $ROOM $B/game.sym $B/$m.z80 --x 1840 --key O --steps 30
  go expect 0 $m-stopped    $PY/python tools/verify_scroll.py $ROOM $B/game.sym $B/$m.z80 --x 1840 --key P --steps 4
done
for m in 48 128; do
  check() { go expect 0 sprites$m-$1 $PY/python tools/verify_scroll.py $CAST $C/game.sym $C/tap$m.z80 "${@:2}"; }
  check slash-floor --player 42 --floor --key S --steps 26
  check walk-floor  --player 10 --floor --key P --steps 30
  check scroll      --player 700 --floor --key P --steps 30
  check left-edge   --player 20 --key OS --steps 30
  check right-edge  --player 1990 --key P --steps 30
done
# The rules against an independent model: random games, then a win, a win with fighting and a game over.
rules() { expect 0 "$1" $PY/python tools/verify_player.py "${@:2}"; }
go rules game-can-be-completed $GAME $G/game.sym $G/game.sna solve "$OUT/route.txt"
go rules game-can-be-fought-through $GAME $G/game.sym $G/game128.sna fight "$OUT/fight.txt"
go rules new-game-after-losing-on-level-2 $GAME $G/game.sym $G/game.sna again "$OUT/again.txt"
go rules game-over $GAME $G/game.sym $G/game.sna lose "$OUT/lose.txt"
go rules enemy-at-the-left-edge $EDGE $E/game.sym $E/game.sna edge
go rules mouse-made-level-can-be-completed $MADE $D/game.sym $D/game.sna solve "$OUT/made.txt"
for n in 1 2 3 4 5 6; do go rules rules-maze-$n $MAZE $Z/game.sym $Z/game.sna random $n 4000 "$OUT/maze$n.txt"; done
go rules over-the-top-and-under-a-ceiling $TOP $U/game.sym $U/game.sna top "$OUT/top.txt"
for n in 1 2 3 4; do go rules rules-top-$n $TOP $U/game.sym $U/game.sna random $n 4000 "$OUT/top$n.txt"; done
for n in 1 2 3 4; do go rules rules-demo-$n $GAME $G/game.sym $G/game.sna random $n 3000; done
for n in 1 2 3 4; do go rules rules-boss-$n $GAME $K/game.sym $K/game.sna random $n 4000 "$OUT/boss$n.txt"; done
go rules boss-can-be-beaten $GAME $K/game.sym $K/game128.sna solve "$OUT/bosswin.txt"
wait
# Every height: these catch tearing at the top of a sprite. They take a third of the processors, beside the rest.
export SWEEP_WORKERS=$(( MOST / 3 )); MOST=$(( MOST - SWEEP_WORKERS ))
sweep() { expect 0 "$1" $PY/python tools/sweep_heights.py "$1" $CAST "${@:2}"; }
sweeps() {
  sweep heights-48-slash         $C/game.sym $C/tap48.z80  --player 60 --key S
  sweep heights-48-scroll        $C/game.sym $C/tap48.z80  --player 700 --key P
  sweep heights-48-jump          $C/game.sym $C/tap48.z80  --player 700 --route 'QP*14 P*12 QO*14 O*12'
  sweep heights-48-top           $C/game.sym $C/tap48.z80  --player 700 --player-y 8 --route 'P*1 QP*30'
  sweep heights-128-slash  $C/game.sym $C/tap128.z80 --player 60 --key S
  sweep heights-128-scroll $C/game.sym $C/tap128.z80 --player 700 --key P
  sweep heights-128-jump   $C/game.sym $C/tap128.z80 --player 700 --route 'QP*14 P*12 QO*14 O*12'
  sweep heights-128-top    $C/game.sym $C/tap128.z80 --player 700 --player-y 8 --route 'P*1 QP*30'
}
sweeps &
# The same games on screen, every frame.
shows() { expect 0 "$1" $PY/python tools/verify_scroll.py "${@:2}"; }
go shows mouse-made-play-through $MADE $D/game.sym $D/game.sna --route "$OUT/made.txt" --steps 300
for m in 48 128; do
  go shows whole-game-$m $GAME $G/game.sym $G/tap$m.z80 --route "$OUT/route.txt" --steps $(route route)
  go shows fight-through-$m $GAME $G/game.sym $G/tap$m.z80 --route "$OUT/fight.txt" --steps $(route fight)
  go shows game-over-$m $GAME $G/game.sym $G/tap$m.z80 --route "$OUT/lose.txt" --steps $(route lose)
  go shows new-game-after-losing-$m $GAME $G/game.sym $G/tap$m.z80 --route "$OUT/again.txt" --steps $(route again)
done
go shows over-the-top-48 $TOP $U/game.sym $U/game.sna --route "$OUT/top.txt" --steps $(route top)
go shows over-the-top-128 $TOP $U/game.sym $U/game128.sna --route "$OUT/top.txt" --steps $(route top)
for n in 1 2; do go shows random-top-48-$n $TOP $U/game.sym $U/game.sna --route "$OUT/top$n.txt" --steps 700; done
for n in 3 4; do go shows random-top-128-$n $TOP $U/game.sym $U/game128.sna --route "$OUT/top$n.txt" --steps 700; done
go shows snapshot-of-a-128k $GAME $G/game.sym $G/game128.sna --route "$OUT/route.txt" --steps 200
go shows tzx-on-a-128k $GAME $G/game.sym $G/tzx128.z80 --route "$OUT/route.txt" --steps 200
for n in 1 2; do go shows random-boss-48-$n $GAME $K/game.sym $K/game.sna --route "$OUT/boss$n.txt" --steps 900; done
for n in 3 4; do go shows random-boss-128-$n $GAME $K/game.sym $K/game128.sna --route "$OUT/boss$n.txt" --steps 900; done
for n in 3 4; do go shows random-game-$n $MAZE $Z/game.sym $Z/game.sna --route "$OUT/maze$n.txt" --steps 700; done
# What is heard: every frame of the chip's registers, and the beeper's pitch and timing.
sounds() { go expect 0 "$1" $PY/python tools/verify_sound.py "${@:2}"; }
for m in 48 128; do
  sounds title-music-$m $GAME $G/game.sym $G/tap$m.z80 title
  sounds sound-of-winning-$m $GAME $G/game.sym $G/tap$m.z80 game "$OUT/fight.txt"
  sounds sound-of-losing-$m $GAME $G/game.sym $G/tap$m.z80 game "$OUT/lose.txt"
done
for m in 48 128; do sounds title-waits-$m $GAME $G/game.sym $G/tap$m.z80 start; done
# The high scores: what goes in the table and where, typing initials, and taking turns with the title screen or picture.
for m in 48 128; do
  go expect 0 scores-table-$m $PY/python tools/verify_scores.py $G/game.sym $G/tap$m.z80 table
  go expect 0 scores-turns-$m $PY/python tools/verify_scores.py $G/game.sym $G/tap$m.z80 turns
  for w in small big; do go expect 0 scores-picture-$w-$m $PY/python tools/verify_scores.py $W-$w/game.sym $W-$w/tap$m.z80 turns; done
done
# Joysticks: the same game as with keys, step for step, and then starting games and entering initials.
for j in kempston sinclair1 sinclair2; do
  go expect 0 $j-game env JOYSTICK=$j $PY/python tools/verify_player.py $GAME $G/game.sym $G/game128.sna fight "$OUT/$j.txt"
  go expect 0 $j-scores-128 env JOYSTICK=$j $PY/python tools/verify_scores.py $G/game.sym $G/tap128.z80 table
done
go expect 0 kempston-scores-48 env JOYSTICK=kempston $PY/python tools/verify_scores.py $G/game.sym $G/tap48.z80 table
go expect 0 sinclair1-turns-48 env JOYSTICK=sinclair1 $PY/python tools/verify_scores.py $G/game.sym $G/tap48.z80 turns
# Levels from tape: good ones, damaged ones, and tapes full of faults left anywhere.
for m in 48 128; do for tape in good bad; do
  go expect 0 $tape-tape-$m $PY/python tools/verify_loading.py $G $m $G/tap$m.z80 $tape
done; go expect 0 big-level-tape-$m $PY/python tools/verify_loading.py build/big $m $G/tap$m.z80; done
# The title picture, from the same tapes, and the game that follows it.
for m in 48 128; do
  for w in small big; do go expect 0 picture-$w-$m $PY/python tools/verify_loading.py $W-$w $m $W-$w/tap$m.z80 picture; done
  for tape in good bad; do go expect 0 picture-$tape-tape-$m $PY/python tools/verify_loading.py $W-big $m $G/tap$m.z80 $tape; done
  go shows picture-then-game-$m $GAME $W-big/game.sym $W-big/tap$m.z80 --route "$OUT/route.txt" --steps 200
done
go expect 0 picture-without-a-title-48 $PY/python tools/verify_loading.py $W-only 48 $G/game.sna picture
go expect 0 picture-without-a-title-128 $PY/python tools/verify_loading.py $W-only 128 $G/game128.sna picture
bad_music() {
  mkdir -p build/bad-tape; cp $G/game.sym $G/game.tap build/bad-tape
  $PY/python - build/bad-tape/game.tap <<'P'
import sys
d = bytearray(open(sys.argv[1], "rb").read())
at, blocks = 0, []
while at < len(d):
    blocks.append(at)
    at += 2 + d[at] + 256 * d[at + 1]
d[next(b for b in blocks[4:] if d[b + 2] == 0x41) + 100] ^= 0x55     # inside the title music
open(sys.argv[1], "wb").write(d)
P
  load build/bad-tape game.tap tap128 -c machine=128
  expect 0 damaged-music-is-skipped $PY/python tools/verify_sound.py $GAME build/bad-tape/game.sym build/bad-tape/tap128.z80 silent; }
go bad_music
sounds every-register-title $CAST $C/game.sym $C/tap128.z80 title
sounds every-register-game $CAST $C/game.sym $C/tap128.z80 game "$OUT/lose.txt"
for r in 0 7 13; do go expect 0 interrupts-row-$r $PY/python tools/verify_interrupts.py $B/game.sym $B/game.sna $r; done
for i in 1 2 3 4; do
  go expect 0 interrupts-sprites-$i $PY/python tools/verify_interrupts.py $C/game.sym $C/game.sna sprites $i/4
  go expect 0 interrupts-top-$i $PY/python tools/verify_interrupts.py $C/game.sym $C/game.sna sprites $i/4 top
  go expect 0 interrupts-music-$i $PY/python tools/verify_interrupts.py $C/game.sym $C/game.sna sprites $i/4 ay
done
go broken early 's/BEAM_WAIT   EQU 195/BEAM_WAIT EQU 15/'
go broken late 's/BEAM_WAIT   EQU 195/BEAM_WAIT EQU 1150/'
go broken shift 's/add a, a\n    add a, a                    ; \(x/add a, a\n    nop ; (x/'
go broken colours 's/ld \(colours_due\), a/nop/'
go broken mask 's/and e\n            or d/or d\n            nop/'
go broken order 's/djnz .sprite\n    jr .hook/jr .hook/'
go broken top-colours 's/COLOUR_DELAY EQU 2/COLOUR_DELAY EQU 0/' $G
go broken move-width 's/BODY_RIGHT  EQU 17/BODY_RIGHT EQU 15/' $Z
go broken move-jump 's/DB -6, -6, -5/DB -6, -6, -6/' $Z
go broken move-ladder 's/    cpl\n    and IS_LADDER\n/    and IS_LADDER\n/' $Z
go broken over-jump 's/(; rising\n)/$1    jr c, \$ + 3\n    xor a\n/' $U
go broken over-land 's/jp m, \.keep_falling/jr c, .keep_falling/' $U
go broken over-hit 's/ABOVE_TOP   EQU 80/ABOVE_TOP EQU 0/' $U
go broken over-lines 's/    bit 0, e\n/    xor a\n/' $U
go broken over-isr 's/    ld e, \(hl\)\n    inc hl\n    ld d, \(hl\)\n    inc hl\n    ld sp, hl/    inc hl\n    inc hl\n    ld sp, hl/'
go broken hit-edge 's/jr z, .none  /ret z  /' $G
go broken hit-left 's/    ld a, h\n    or a\n    jp m, \.starts_left[^\n]*/    jr c, .starts_left\n    ld a, h\n    or a/' $E
go broken move-hazard 's/HAZARD_DAMAGE   EQU 2/HAZARD_DAMAGE EQU 1/' $Z
go broken hit-twice 's/HIT_STEPS   EQU 16/HIT_STEPS EQU 4/' $G
go broken move-crumble 's/CRUMBLE_STEPS       EQU 12/CRUMBLE_STEPS EQU 13/' $Z
go broken move-restore 's/    dec c\n    ld a, d\n    ld \(bc\), a\n/    dec c\n/' $Z
go broken boss-anger 's/    srl a\n    cp \(iy \+ S_HEALTH\)/    rra\n    cp (iy + S_HEALTH)/' $K
go broken boss-shot 's/SHOT_SPEED      EQU 4/SHOT_SPEED EQU 6/' $K
go broken ay-order 's/xor 16                      ; the other/nop ; the other/' $G
go broken ay-effect 's/and 0b11011011/and 0b11111111/' $G
go broken ay-repeat 's/    ld hl, \(repeat_return\)\n/    nop\n/' $G
go broken beep-pitch 's/    ld a, \(\.loop\)  /    nop  /' $G
go broken move-sound 's/    ld a, SFX_CRUMBLE\n/    ld a, SFX_JUMP\n/' $Z
go broken show-blink 's/    ret m  /    nop  /' $G
go broken load-table 's/    ld \(hl\), IM2_BYTE\n    ldir/    ld (hl), IM2_BYTE\n    nop\n    nop/' $G
go broken load-tune 's/        ld \(iy \+ T_BANK\), 0\n//' $G
go broken load-damage 's/    call load_bytes\n    pop de\n    ret c/    call load_bytes\n    pop de\n    ret/' $G
go broken load-bank 's/    or c\n    jr nz, .part\n/    or c\n/' build/big
go broken picture-bank 's/    ld a, \(picture_entry \+ T_BANK\)/    ld a, ROM_BANK/' $W-big
go broken picture-there 's/    ld a, 1\n    ld \(picture_there\), a/    ld a, 1/' $W-big
go broken show-score 's/TEXT_LEFT \+ 10/TEXT_LEFT + 9/' $G
go broken ay-page 's/    ld \(page_waits\), a\n    ld a, TITLE_TUNE/    ld a, TITLE_TUNE/' $G
go broken beep-page 's/    ld \(beeper_at\), hl\n    call between_rows/    call between_rows/' $G
go broken scores-tie 's/    scf\n\.different/.different/' $G
go broken scores-held 's/ld bc, ANY_HELD/ld bc, NOTHING_HELD/' $G
go broken scores-freeze 's/    ld \(page_waits\), a          ;/    nop ;/' $G
go broken scores-down 's/    call nz, \.move_down/    nop/' $G
go broken scores-turns 's/res 6, h\n/res 6, h\n        inc l\n/' $W-small
go broken stick-sides 's/    xor 3  /    nop  /' $G
go broken scores-no-kempston 's/        sub 3\n/        or 1\n/' $G
go broken scores-delete 's/    jp nc, \.typing              ; no/    nop ; no/; s/    ld c, ANY_HELD              ; if/    nop ; if/' $G
go broken isr 's/ld hl, 0\n    jr c, .on_screen/ld hl, 257\n    jr c, .on_screen/'
go broken isr-data 's/    ld h, d\n    ld l, e\n.on_screen/.on_screen/'
wait
cat "$OUT"/heights-*[hlp] "$OUT/game-can-be-completed" "$OUT/game-can-be-fought-through" "$OUT/new-game-after-losing-on-level-2" $(ls "$OUT"/*-tape-* | grep -v result) "$OUT/game-over" "$OUT/mouse-made-level-can-be-completed" "$OUT/over-the-top-and-under-a-ceiling" "$OUT"/scores-*[0-9] | sed 's/^/        /'
! grep -q WRONG "$OUT"/*.result
