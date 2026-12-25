; ---------------------------------------------------------------------------
; Hits. Runs after everything has moved, on the positions about to be drawn.
;
; Boxes come from the studio: x, y, width, height in sprite pixels, 16 bytes a frame:
; facing right body, attack; then facing left body, attack.
BODY_BOX    EQU 0
ATTACK_BOX  EQU 4
ABOVE_TOP   EQU 80              ; added to heights here, so that those above the top are not below 0

update_combat:
    ld a, (game_state)
    or a
    ret nz
    IF ENEMY_COUNT
    ld a, (player_mode)
    cp SLASHING
    jr nz, .no_swing
    IF HAS_WEAPON
        ld ix, weapon
        ld a, (ix + E_KIND)
        or a
        jr z, .no_swing
        ld hl, weapon_boxes
    ELSE
        ld ix, player
        ld hl, player_boxes
    ENDIF
    ld a, ATTACK_BOX
    call find_box
    call set_target
    jr z, .no_swing             ; no reach on this frame
    ld ix, enemies
    ld iy, slots
    ld b, ENEMY_COUNT
.swing_at:
    push bc
    ld a, (ix + E_KIND)
    or a
    jr z, .missed
    ld a, (iy + S_BLINK)        ; one swing hits each enemy once
    or a
    jr nz, .missed
    ld a, BODY_BOX
    call touches_target
    call c, hit_enemy
.missed:
    call next_slot
    pop bc
    djnz .swing_at
.no_swing:
    ld a, (player_safe)
    or a
    ret nz
    ld ix, player
    ld hl, player_boxes
    ld a, BODY_BOX
    call find_box
    call set_target
    ret z
    ld ix, enemies
    ld iy, slots
    ld b, ENEMY_COUNT
.harm:
    push bc
    ld a, (ix + E_KIND)
    or a
    jr z, .safe
    ld a, (iy + S_DAMAGE)       ; some enemies are only in the way
    or a
    jr z, .safe
    ld a, ATTACK_BOX
    call touches_target
    jr nc, .safe
    pop bc
    ld a, (iy + S_DAMAGE)
    jp hurt_player
.safe:
    call next_slot
    pop bc
    djnz .harm
    ENDIF
    ret

; IX = entity, HL = its boxes, A = which box. Returns the box for its frame in HL.
find_box:
    ld e, a
    ld a, (ix + E_FACING)
    add a, a
    add a, a
    add a, a
    add a, e
    ld e, a
    ld d, 0
    add hl, de
    ld e, (ix + E_FRAME)
    ex de, hl
    ld h, 0
    add hl, hl
    add hl, hl
    add hl, hl
    add hl, hl
    add hl, de
    ret

    IF ENEMY_COUNT
next_slot:
    ld bc, E_SIZE
    add ix, bc
    ld bc, S_SIZE
    add iy, bc
    ret

; IX = entity, HL = box. Remembers where the box is in the level. Returns Z if it is empty.
set_target:
    ld e, (hl)
    ld d, 0
    inc hl
    ld a, (hl)
    add a, (ix + E_Y)
    add a, ABOVE_TOP
    ld (target_y), a
    inc hl
    ld a, (hl)
    ld (target_w), a
    or a
    ret z
    inc hl
    ld a, (hl)
    ld (target_h), a
    ld l, (ix + E_X)
    ld h, (ix + E_X + 1)
    add hl, de
    ld (target_x), hl
    or 1
    ret

; IX = enemy, IY = its slot, A = which box. Returns carry if it overlaps the target.
; Ropes never do.
touches_target:
    ld c, a
    ld a, (iy + S_BEHAVIOUR)
    cp DOES_SWING
    ret z                       ; and no carry
    ld a, c
    ld l, (iy + S_BOXES)
    ld h, (iy + S_BOXES + 1)
    call find_box
    ld c, (hl)
    inc hl
    ld a, (hl)
    ld (.top + 1), a
    inc hl
    ld e, (hl)                  ; width
    inc hl
    ld d, (hl)                  ; height
    ld a, e
    or a
    ret z
    push de
    ld l, (ix + E_X)
    ld h, (ix + E_X + 1)
    ld b, 0
    add hl, bc
    ld de, (target_x)
    or a
    sbc hl, de
    pop de
    ld a, h
    or a
    jp m, .starts_left          ; by sign: a sword held at the left edge has an X below 0
    ret nz
    ld a, (target_w)
    dec a
    cp l
    ccf
    ret nc
    jr .top
.starts_left:
    inc h
    jr nz, .none                ; more than 256 pixels away
    ld a, l
    add a, e
    ret nc
    jr z, .none                 ; edges that only meet do not touch
.top:
    ld a, 0
    add a, (ix + E_Y)
    add a, ABOVE_TOP
    ld hl, target_y
    sub (hl)
    jr c, .starts_above
    ld hl, target_h
    cp (hl)
    ret
.starts_above:
    add a, d
    ret nc
    ret nz
.none:
    or a
    ret

target_x:   DW 0
target_y:   DB 0
target_w:   DB 0
target_h:   DB 0
    ENDIF
