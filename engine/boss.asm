; ---------------------------------------------------------------------------
; A boss fills all three enemy slots: its lower half, which does the thinking, its upper
; half, which follows, and the shot it throws. All three are awake from the start of the
; level, in that order, so each is always in the same place.
;
; The boss walks towards the player, stops, winds up and throws. Shots go by turns low, to
; jump over, and high, to crouch under. Below half its health it waits less between them.
BOSS        EQU enemies
BOSS_SLOT   EQU slots
BOSS_TOP    EQU enemies + E_SIZE
TOP_SLOT    EQU slots + S_SIZE
SHOT        EQU enemies + E_SIZE * 2
SHOT_SLOT   EQU slots + S_SIZE * 2

; S_PHASE counts down through these
ATTACK_STEPS    EQU 24          ; from winding up to walking again
THROWN          EQU 12          ; steps left when the shot leaves
CALM_STEPS      EQU 50          ; walking between attacks
ANGRY_STEPS     EQU 26
BOSS_DYING      EQU 50          ; blinking before it is gone
SHOT_SPEED      EQU 4
SHOT_LOW        EQU 16          ; below the top of the lower half
    ASSERT BOSS_HEIGHT == 48

; IX = enemy, IY = its slot, A = S_BEHAVIOUR
update_boss:
    ASSERT DOES_BOSS + 1 == DOES_BOSS_TOP && DOES_BOSS + 2 == DOES_SHOT
    sub DOES_BOSS
    jr z, .boss
    dec a
    jp nz, .shot
; The upper half copies the lower.
    ld hl, BOSS
    ld de, BOSS_TOP
    ldi
    ldi                         ; x
    inc hl
    inc de
    ldi                         ; facing
    ldi                         ; frame
    ldi                         ; kind
    ld a, (BOSS_SLOT + S_BLINK)
    ld (TOP_SLOT + S_BLINK), a
    ret

.boss:
    ld a, (iy + S_BLINK)
    or a
    jr z, .steady
    dec a
    jr nz, .blink
    or (iy + S_HEALTH)
    ld a, 0
    jr nz, .blink
    ld a, (player_mode)         ; the end, once the player has landed
    or a
    ld a, 1
    jr nz, .blink
    ld (ix + E_KIND), 0
    jp level_complete
.blink:
    ld (iy + S_BLINK), a
    and 2
    rrca
    rrca                        ; bit 7 while it is not drawn
.steady:
    or 2
    ld (ix + E_KIND), a
    ld a, (iy + S_HEALTH)
    or a
    ret z
    call animate
    ld l, (ix + E_X)            ; it only fights where it can be seen
    ld h, (ix + E_X + 1)
    ld de, (camera_x)
    or a
    sbc hl, de
    ld a, h
    or a
    ret nz
    ld a, l
    cp WIN_COLS * 8
    ret nc

    ld a, (iy + S_PHASE)
    or a
    jr nz, .count
    ld hl, (LV_BOSS_WALK)
    call play_animation
    ld a, (LV_BOSS)             ; all its health
    srl a
    cp (iy + S_HEALTH)
    ld a, CALM_STEPS + ATTACK_STEPS
    jr c, .count
    ld a, ANGRY_STEPS + ATTACK_STEPS
.count:
    dec a
    ld (iy + S_PHASE), a
    cp THROWN
    jr z, .throw
    cp ATTACK_STEPS
    ret c
    ld hl, (LV_BOSS_ATTACK)
    jp z, play_animation
    ld a, (steps)
    rra
    ret c
    call walk_enemy
    ld hl, (player + E_X)       ; after walking, which turns round at the end of its ground
    ld e, (ix + E_X)
    ld d, (ix + E_X + 1)
    or a
    sbc hl, de
    ld a, 0
    rla
    ld (ix + E_FACING), a
    ret

.throw:
    ld a, (SHOT_SLOT + S_PHASE)
    xor SHOT_LOW
    ld (SHOT_SLOT + S_PHASE), a
    add a, (ix + E_Y)
    ld (SHOT + E_Y), a
    ld l, (ix + E_X)
    ld h, (ix + E_X + 1)
    ld de, 4                    ; the shot is 16 wide and the boss 24
    add hl, de
    ld (SHOT + E_X), hl
    ld a, (ix + E_FACING)
    ld (SHOT + E_FACING), a
    ld a, 2
    ld (SHOT + E_KIND), a
    ret

.shot:
    call animate
    ld l, (ix + E_X)
    ld h, (ix + E_X + 1)
    ld de, SHOT_SPEED
    ld a, (ix + E_FACING)
    or a
    jr z, .fly
    ld de, -SHOT_SPEED
.fly:
    add hl, de
    ld (ix + E_X), l
    ld (ix + E_X + 1), h
    ld e, (ix + E_MAX)
    ld d, (ix + E_MAX + 1)
    or a
    sbc hl, de
    ret c                       ; past either end is more than the limit
    ld (ix + E_KIND), 0
    ret

; IX = enemy, IY = its slot, A = S_BEHAVIOUR: a sword has hit part of a boss, or its shot.
hit_boss:
    cp DOES_SHOT
    jr nz, .hurt
    ld (ix + E_KIND), 0         ; shots can be knocked away
    ld a, SFX_HIT_ENEMY
    jp play_sound
.hurt:
    ld a, BOSS_DUE
    call status_changed
    ld a, (weapon_power)
    ld c, a
    ld hl, BOSS_SLOT + S_HEALTH
    ld a, (hl)
    sub c
    jr nc, .left
    xor a
.left:
    ld (hl), a
    or a
    ld b, HIT_STEPS
    ld a, SFX_HIT_ENEMY
    jr nz, .blink
    xor a
    ld (SHOT + E_KIND), a
    ld (BOSS_SLOT + S_DAMAGE), a
    ld (TOP_SLOT + S_DAMAGE), a
    ld a, (BOSS_SLOT + S_POINTS)
    call add_score
    ld b, BOSS_DYING
    ld a, SFX_BEAT_ENEMY
.blink:
    ld hl, BOSS_SLOT + S_BLINK
    ld (hl), b
    ld hl, TOP_SLOT + S_BLINK
    ld (hl), b
    jp play_sound
