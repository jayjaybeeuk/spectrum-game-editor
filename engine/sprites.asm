; ---------------------------------------------------------------------------
; Sprites.
;
; A sprite is drawn as soon as the background row under its feet is finished, so
; sprites keep ahead of the beam wherever they are. update_sprites writes a
; "display list" and points the finished row at sprite_hook; the renderer then
; reads the list with SP:
;
;   DW draw_N, screen, data : DB first lines, lines left     one per sprite
;   DW resume_rows, next row                                 after each row

E_X         EQU 0               ; world position, always even
E_Y         EQU 2               ; signed: the player, and so the weapon, can be above the top
E_FACING    EQU 3               ; 0 = right, 1 = left
E_FRAME     EQU 4
E_KIND      EQU 5               ; 0 = hidden, 1 = cached, 2 = stored pre-shifted
E_FRAMES    EQU 6
E_ANIM      EQU 8
E_POS       EQU 10
E_TIMER     EQU 11
E_MIN       EQU 12              ; patrol limits
E_MAX       EQU 14
E_SIZE      EQU 16
ENTITIES    EQU ENEMY_COUNT + 2

; What only enemies need, kept apart in the same order
S_SPAWN     EQU 0               ; which of the level's enemies this is
S_BLINK     EQU 1               ; steps until it can be hit again
S_PHASE     EQU 2
S_BASE_Y    EQU 3
S_BEHAVIOUR EQU 4
S_HEALTH    EQU 5
S_DAMAGE    EQU 6               ; a rope keeps its handhold in these two
S_HAND_X    EQU 6
S_POINTS    EQU 7
S_HAND_Y    EQU 7
S_BOXES     EQU 8
S_SIZE      EQU 10
HIT_STEPS   EQU 16              ; longer than one swing

PLAYER_AT   EQU 88              ; where the player stays while the room scrolls

; ---------------------------------------------------------------------------
sprite_hook:
    ld sp, (list_ptr)
    pop ix
    jp (ix)

resume_rows:
    pop iy
    ld (list_ptr), sp
    ld a, (pair_page)
    ld c, a
    ld a, (colours_due)
    jp (iy)

; Draws lines of (mask, pixels) pairs, alternately rightwards and leftwards.
; B = lines before the next character row, C = lines after that.
; begin_r and begin_l name the two places a sprite can begin, for those with lines left out.
    MACRO DRAW width, begin_r, begin_l
        pop hl
        pop de
        pop bc
        ld (list_ptr), sp
        ex de, hl
        ld sp, hl
        ex de, hl
begin_r:
        DUP width - 1
            pop de
            ld a, (hl)
            and e
            or d
            ld (hl), a
            inc l
        EDUP
        pop de
        ld a, (hl)
        and e
        or d
        ld (hl), a
        inc h
        dec b
        jr z, .row_then_left
begin_l:
        DUP width - 1
            pop de
            ld a, (hl)
            and e
            or d
            ld (hl), a
            dec l
        EDUP
        pop de
        ld a, (hl)
        and e
        or d
        ld (hl), a
        inc h
        djnz begin_r
        NEXT_ROW
        jr c, begin_r
        ld a, h
        sub 8
        ld h, a
        jp begin_r
.row_then_left:
        NEXT_ROW
        jr c, begin_l
        ld a, h
        sub 8
        ld h, a
        jp begin_l
    ENDM

; Set B and C for the next character row and move L down. Carry = next screen third.
    MACRO NEXT_ROW
        ld a, c
        or a
        jp z, sprite_hook
        ld b, 8
        sub b
        jr nc, .full
        ld b, c
        xor a
.full:
        ld c, a
        ld a, l
        add a, 32
        ld l, a
    ENDM

draw_1:
    DRAW 1, draw_1_right, draw_1_left
draw_2:
    DRAW 2, draw_2_right, draw_2_left
draw_3:
    DRAW 3, draw_3_right, draw_3_left
draw_4:
    DRAW 4, draw_4_right, draw_4_left

; The player and weapon with some lines above the top. The first line drawn can be one that
; goes leftwards. The list has the address of the pair before it, which an interrupt needs in DE.
clip_3_right:
    ld ix, draw_3_right
    jr clipped
clip_4_right:
    ld ix, draw_4_right
    jr clipped
clip_3_left:
    ld ix, draw_3_left
    jr clipped
clip_4_left:
    ld ix, draw_4_left
clipped:
    pop iy
    pop hl
    pop bc
    ld (list_ptr), sp
    ld e, (hl)
    inc hl
    ld d, (hl)
    inc hl
    ld sp, hl
    ld a, iyh
    ld h, a
    ld a, iyl
    ld l, a
    jp (ix)

draw_routines:
    DW draw_1, draw_2, draw_3, draw_4
    DW clip_3_right, clip_4_right, clip_3_left, clip_4_left

; ---------------------------------------------------------------------------
WAKES_PER_STEP  EQU 4           ; 32 enemies take 8 steps, or 16 pixels

update_sprites:
    ld hl, steps
    inc (hl)
    IF CRUMBLE_CELLS
        ld hl, crumbling
        ld b, CRUMBLING_AT_ONCE
.crumble:
        ld a, (hl)
        or a
        jr z, .not_crumbling
        dec (hl)
        inc hl
        call z, crumble_now
        dec hl
.not_crumbling:
        inc hl
        inc hl
        inc hl
        djnz .crumble
    ENDIF
    IF ENEMY_COUNT
        ld ix, enemies
        ld iy, slots
        ld b, ENEMY_COUNT
.enemy:
        push bc
        ld a, (ix + E_KIND)
        or a
        call nz, update_enemy
        call next_slot
        pop bc
        djnz .enemy
        DUP WAKES_PER_STEP
            xor a
            call wake_next_enemy
        EDUP
    ENDIF
    call print_message
    call update_status
    call update_player
    call update_combat
    ld a, (restart_due)
    dec a
    jp z, start_level           ; the main loop sees to the other kinds

; ---------------------------------------------------------------------------
build_display_list:
    ; Send the rows hooked last time straight on to the next row again.
    ld hl, row_used
    ld b, WIN_ROWS
.unhook:
    ld a, (hl)
    or a
    jr z, .not_hooked
    ld (hl), 0
    push hl
    push bc
    ld a, WIN_ROWS
    sub b
    call find_hook              ; DE = operand
    ld hl, ROW_SIZE - NEXT
    add hl, de                  ; the next row follows directly
    ex de, hl
    ld (hl), e
    inc hl
    ld (hl), d
    pop bc
    pop hl
.not_hooked:
    inc l
    djnz .unhook

    ld ix, enemies
    ld iy, pending
    ld b, ENTITIES
.place:
    push bc
    call place_sprite
    ld bc, E_SIZE
    add ix, bc
    ld bc, P_SIZE
    add iy, bc
    pop bc
    djnz .place

    ; Copy the sprites to the list in the order the rows finish.
    ld de, display_list
    ld (list_ptr), de
    ld c, 0                     ; row
.row:
    ld b, high row_used
    ld a, low row_used
    add a, c
    ld l, a
    ld h, b
    ld a, (hl)
    or a
    jr z, .next
    ld hl, pending
    ld b, ENTITIES
.sprite:
    ld a, (hl)
    inc hl
    cp c
    jr nz, .skip
    push bc
    ld bc, P_SIZE - 1
    ldir
    pop bc
    djnz .sprite
    jr .hook
.skip:
    ld a, l
    add a, P_SIZE - 1
    ld l, a
    jr nc, .same_page
    inc h
.same_page:
    djnz .sprite
.hook:
    ; Hook this row and return to the one it would have gone to.
    ex de, hl                   ; HL = list
    ld a, c
    call find_hook              ; DE = operand
    ld (hl), low resume_rows
    inc hl
    ld (hl), high resume_rows
    inc hl
    ld a, (de)
    ld (hl), a
    ld a, low sprite_hook
    ld (de), a
    inc hl
    inc de
    ld a, (de)
    ld (hl), a
    ld a, high sprite_hook
    ld (de), a
    inc hl
    ex de, hl
.next:
    inc c
    ld a, c
    cp WIN_ROWS
    jr nz, .row
    ret

; A = row. Returns the address of its "next row" operand in DE. Keeps HL and BC.
find_hook:
    add a, a
    add a, low row_hooks
    ld e, a
    ld d, high row_hooks
    ld a, (de)
    push af
    inc e
    ld a, (de)
    ld d, a
    pop af
    ld e, a
    ret

    ALIGN 64                    ; the two tables below must not cross a page
row_hooks:
row = 0
    DUP WIN_ROWS
        DW row_code + row * ROW_SIZE + NEXT
row = row + 1
    EDUP
row_used:
    DS WIN_ROWS                 ; 1 when a sprite's feet are in the row
    ASSERT high row_hooks == high ($ - 1)

; ---------------------------------------------------------------------------
; IX = entity, IY = pending record: row (0xFF = not drawn) then a display list entry.
P_SIZE      EQU 9

place_sprite:
    ld (iy + 0), 0xFF
    ld a, (ix + E_KIND)
    or a
    ret z
    ret m                       ; bit 7 = blinking, and off at the moment
    ; Screen position + 24, so 0 is the left edge of the black columns.
    ld l, (ix + E_X)
    ld h, (ix + E_X + 1)
    ld de, 24
    add hl, de
    ld de, (camera_x)
    or a
    sbc hl, de
    ld a, h
    or a
    ret nz
    ld a, l
    or a
    ret z
    cp 24 + WIN_COLS * 8
    ret nc
    ld c, a
    and 6
    ld b, a                     ; B = shift * 2
    srl c
    srl c
    srl c                       ; C = screen column

    ld l, (ix + E_FRAME)
    ld h, 0
    add hl, hl
    ld a, (ix + E_FACING)
    or l
    ld l, a
    add hl, hl
    add hl, hl                  ; (frame * 2 + facing) * 4
    ld a, (ix + E_KIND)
    dec a
    jr z, .cached

    add hl, hl
    add hl, hl
    add hl, hl
    ld a, b
    add a, a
    add a, a
    or l
    ld l, a                     ; ((frame * 2 + facing) * 4 + shift) * 8
    ld e, (ix + E_FRAMES)
    ld d, (ix + E_FRAMES + 1)
    add hl, de
    ld a, (hl)
    ld (iy + 5), a
    inc hl
    ld a, (hl)
    ld (iy + 6), a
    inc hl
    ld b, (hl)                  ; width
    inc hl
    ld d, (hl)                  ; height
    inc hl
    ld a, (hl)
    add a, c
    ld c, a
    inc hl
    ld a, (hl)
    jr .set

.cached:
    ld e, (ix + E_FRAMES)
    ld d, (ix + E_FRAMES + 1)
    add hl, de
    ld e, (hl)
    inc hl
    ld d, (hl)
    inc hl
    push hl
    push bc
    call fill_cache             ; HL = shifted data
    pop bc
    ld (iy + 5), l
    ld (iy + 6), h
    pop hl
    ld d, (hl)                  ; height
    inc hl
    ld a, b
    or a
    ld b, 3
    jr z, .no_shift
    inc b
.no_shift:
    ld a, (hl)

; A = lines cropped from the top, B = width, C = column, D = height
.set:
    add a, (ix + E_Y)
    ld e, a                     ; first line
    add a, d
    dec a
    cp WIN_ROWS * 8
    ret nc                      ; below the bottom, or all of it above the top
    rrca
    rrca
    rrca
    and 31
    ld (iy + 0), a
    bit 7, e
    call nz, clip_top
    add a, low row_used
    ld l, a
    ld h, high row_used
    ld (hl), 1
    ld a, b
    add a, a
    ld hl, draw_routines - 2
    add a, l
    ld l, a
    jr nc, .same_page
    inc h
.same_page:
    ld a, (hl)
    ld (iy + 1), a
    inc hl
    ld a, (hl)
    ld (iy + 2), a
    ld a, e
    add a, a
    add a, a
    and 0xE0
    or c
    ld (iy + 3), a
    ld a, e
    rrca
    rrca
    rrca
    and 0x18
    ld b, a
    ld a, e
    and 7
    ld c, a
    or b
    or SCREEN / 256
    ld (iy + 4), a
    ld a, 8
    sub c                       ; lines left in this character row
    cp d
    jr c, .crosses
    ld a, d
.crosses:
    ld (iy + 8), a              ; popped into B
    ld b, a
    ld a, d
    sub b
    ld (iy + 7), a              ; popped into C
    ret

; ---------------------------------------------------------------------------
; DE = unshifted frame, (HL) = height, B = shift * 2, IX = entity.
; Returns the frame shifted, reusing the last result when nothing has changed.
CACHE_SIZE  EQU 3 + 2 + 24 * 4 * 2

fill_cache:
    ld a, (hl)
    srl a
    ld (.pairs + 2), a
    ld hl, player_cache
    IF HAS_WEAPON
        ld a, (ix + E_FRAMES)
        cp low weapon_frames
        jr nz, .chosen
        ld a, (ix + E_FRAMES + 1)
        cp high weapon_frames
        jr nz, .chosen
        ld hl, weapon_cache
.chosen:
    ENDIF
    ld a, (hl)
    cp e
    jr nz, .fill
    inc hl
    ld a, (hl)
    dec hl
    cp d
    jr nz, .fill
    inc hl
    inc hl
    ld a, (hl)
    dec hl
    dec hl
    cp b
    jr nz, .fill
    ld de, 5
    add hl, de
    ret
.fill:
    ld (hl), e
    inc hl
    ld (hl), d
    inc hl
    ld (hl), b
    inc hl
    inc hl                      ; two spare bytes for the interrupt routine
    inc hl
    push hl
    push ix
    push iy
    push hl
    pop ix
    ex de, hl
.pairs:
    ld iyl, 0
    ld a, b
    or a
    jr z, shift_0
    cp 4
    jp c, shift_2
    jp z, shift_4
    jp shift_6

    MACRO STORE_4 first, step
        ld (ix + first), b
        ld (ix + first + step), c
        ld (ix + first + step * 2), d
        ld (ix + first + step * 3), e
    ENDM

    ; Four to the right: swap the halves of each byte, then join each to its neighbour.
    MACRO SWAP_HALVES
        ld a, (hl)
        inc hl
        rrca
        rrca
        rrca
        rrca
    ENDM
    MACRO SHIFT_LINE_4 first, step, fill
        SWAP_HALVES
        ld b, a
        IF fill
            or 0xF0
        ELSE
            and 0x0F
        ENDIF
        ld (ix + first), a
        SWAP_HALVES
        ld c, a
        xor b
        and 0x0F
        xor b
        ld (ix + first + step), a
        SWAP_HALVES
        ld b, a
        xor c
        and 0x0F
        xor c
        ld (ix + first + step * 2), a
        ld a, b
        IF fill
            or 0x0F
        ELSE
            and 0xF0
        ENDIF
        ld (ix + first + step * 3), a
    ENDM

    MACRO SHIFT_LINE bits, first, step
      IF bits == 4
        SHIFT_LINE_4 first, step, 1
        SHIFT_LINE_4 first + 1, step, 0
      ELSE
        IF bits == 6            ; same as two to the left, one byte along
            ld c, (hl)
            inc hl
            ld d, (hl)
            inc hl
            ld e, (hl)
            inc hl
            ld b, 0xFF
            DUP 2
                scf
                rl e
                rl d
                rl c
                rl b
            EDUP
        ELSE
            ld b, (hl)
            inc hl
            ld c, (hl)
            inc hl
            ld d, (hl)
            inc hl
            ld e, 0xFF
            DUP bits
                scf
                rr b
                rr c
                rr d
                rr e
            EDUP
        ENDIF
        STORE_4 first, step
        IF bits == 6
            ld c, (hl)
            inc hl
            ld d, (hl)
            inc hl
            ld e, (hl)
            inc hl
            ld b, 0
            DUP 2
                sla e
                rl d
                rl c
                rl b
            EDUP
        ELSE
            ld b, (hl)
            inc hl
            ld c, (hl)
            inc hl
            ld d, (hl)
            inc hl
            ld e, 0
            DUP bits
                srl b
                rr c
                rr d
                rr e
            EDUP
        ENDIF
        STORE_4 first + 1, step
      ENDIF
    ENDM

    MACRO SHIFT_FRAME bits
.pair:
        SHIFT_LINE bits, 0, 2
        SHIFT_LINE bits, 14, -2
        ld de, 16
        add ix, de
        dec iyl
        jp nz, .pair
        jp shift_done
    ENDM

shift_0:
    DUP 3, index
        ld a, (hl)
        inc hl
        ld (ix + index * 2), a
    EDUP
    DUP 3, index
        ld a, (hl)
        inc hl
        ld (ix + index * 2 + 1), a
    EDUP
    DUP 3, index
        ld a, (hl)
        inc hl
        ld (ix + 10 - index * 2), a
    EDUP
    DUP 3, index
        ld a, (hl)
        inc hl
        ld (ix + 11 - index * 2), a
    EDUP
    ld de, 12
    add ix, de
    dec iyl
    jr nz, shift_0
shift_done:
    pop iy
    pop ix
    pop hl
    ret
shift_2:
    SHIFT_FRAME 2
shift_4:
    SHIFT_FRAME 4
shift_6:
    SHIFT_FRAME 6

; ---------------------------------------------------------------------------
; HL = animation. Carries on if it is already playing.
play_animation:
    ld a, l
    cp (ix + E_ANIM)
    jr nz, .new
    ld a, h
    cp (ix + E_ANIM + 1)
    ret z
.new:
    ld (ix + E_ANIM), l
    ld (ix + E_ANIM + 1), h
restart_animation:
    ld (ix + E_POS), 0
show_step:
    ld l, (ix + E_ANIM)
    ld h, (ix + E_ANIM + 1)
    ld e, (ix + E_POS)
    ld d, 0
    add hl, de
    ld a, (hl)
    cp 0xFF
    ret z
    ld (ix + E_FRAME), a
    inc hl
    ld a, (hl)
    ld (ix + E_TIMER), a
    ret

; Moves the animation on one step. Returns Z when it has just wrapped round.
animate:
    dec (ix + E_TIMER)
    ret nz
    inc (ix + E_POS)
    inc (ix + E_POS)
    call show_step
    cp 0xFF
    ret nz
    call restart_animation
    xor a
    ret

; ---------------------------------------------------------------------------
; Enemies. Only those near the window are awake, in one of ENEMY_COUNT slots.
; They wake just out of sight, wherever the level places them, and go back to
; sleep once both they and that place are out of range.
    IF ENEMY_COUNT
NEAR_LEFT       EQU 48
NEAR_WIDTH      EQU NEAR_LEFT + WIN_COLS * 8 + 24

; HL = x. Returns carry if it is near the window. Keeps HL and BC.
near_window:
    IF HAS_BOSS
        ld a, (LV_BOSS)         ; a boss never sleeps
        add a, 255
        ret c
    ENDIF
    push hl
    ld de, (camera_x)
    or a
    sbc hl, de
    ld de, NEAR_LEFT
    add hl, de
    ld de, NEAR_WIDTH
    or a
    sbc hl, de
    pop hl
    ret

; HL = enemy number. Returns its place in the level's list. Keeps BC.
spawn_address:
    ld h, 0
    add hl, hl
    ld d, h
    ld e, l
    add hl, hl
    add hl, hl
    add hl, hl
    add hl, de                  ; 18 bytes each
    ld de, (LV_SPAWN_LIST)
    add hl, de
    ret

; Look at one more enemy and wake it if it should be. A = 0 to leave it asleep if in view.
wake_next_enemy:
    ld (.even_in_view + 1), a
    ld a, (next_spawn)
    inc a
    ld hl, LV_SPAWNS
    cp (hl)
    jr c, .in_range
    xor a
.in_range:
    ld (next_spawn), a
    ld c, a
    ld l, a
    ld h, 0
    ld de, spawn_awake
    add hl, de
    ld a, (hl)
    or a
    ret nz
    push hl
    ld l, c
    call spawn_address
    ld a, (hl)
    inc hl
    push hl
    ld h, (hl)
    ld l, a
    call near_window
    jr nc, .asleep
.even_in_view:
    ld a, 0
    or a
    jr nz, .find_slot
    ld de, (camera_x)
    or a
    sbc hl, de
    ld de, 24
    add hl, de
    ld a, h
    or a
    jr nz, .find_slot           ; off the left edge
    ld a, l
    dec a
    cp 24 + WIN_COLS * 8 - 1
    jr c, .asleep
.find_slot:
    ld ix, enemies
    ld iy, slots
    ld b, ENEMY_COUNT
.slot:
    ld a, (ix + E_KIND)
    or a
    jr z, .wake
    ld de, E_SIZE
    add ix, de
    ld de, S_SIZE
    add iy, de
    djnz .slot
.asleep:
    pop hl
    pop hl
    ret
.wake:
    ld (iy + 0), c
    pop hl
    dec hl
    push ix
    pop de
    ld bc, 4                    ; x, y, facing
    ldir
    inc de                      ; frame
    inc de                      ; kind
    ld bc, 4                    ; frames, animation
    ldir
    inc de
    inc de
    ld bc, 4                    ; limits
    ldir
    push iy
    pop de
    inc de                      ; spawn
    ld b, 0
    ex de, hl
    ld (hl), b                  ; blink
    inc hl
    ld (hl), b                  ; phase
    inc hl
    ld a, (ix + E_Y)
    ld (hl), a                  ; the height it moves about
    inc hl
    ex de, hl
    ld c, 6                     ; behaviour, health, damage, points, boxes
    ldir
    ld (ix + E_KIND), 2
    call restart_animation
    pop hl
    ld (hl), 1
    ret

; IX = enemy, IY = the slot's enemy number
update_enemy:
    IF HAS_BOSS
        ld a, (iy + S_BEHAVIOUR)
        cp DOES_BOSS
        jp nc, update_boss
    ENDIF
    ld l, (ix + E_X)
    ld h, (ix + E_X + 1)
    call near_window
    jr c, .awake
    ld l, (iy + 0)
    call spawn_address
    ld a, (hl)
    inc hl
    ld h, (hl)
    ld l, a
    call near_window
    jr c, .awake
    ld (ix + E_KIND), 0
    ld l, (iy + 0)
    ld h, 0
    ld de, spawn_awake
    add hl, de
    ld (hl), 0
    ret
.awake:
    call animate
    ld a, (iy + S_BLINK)
    or a
    jr z, .steady
    dec a
    ld (iy + S_BLINK), a
    and 2
    rrca
    rrca                        ; bit 7 while it is not drawn
.steady:
    or 2
    ld (ix + E_KIND), a
    ld a, (iy + S_BEHAVIOUR)
    ASSERT DOES_PATROL == 0 && DOES_FLY == 1 && DOES_JUMP == 2 && DOES_SWING == 3
    or a
    jr z, .patrol
    dec a
    jr z, .fly
    dec a
    jr nz, .swing
    ld a, (iy + S_PHASE)        ; jump: hop, then walk until it comes round again
    inc a
    and HOP_EVERY - 1
    ld (iy + S_PHASE), a
    cp HOP_STEPS
    jr nc, .patrol
    ld hl, hop
    jr .set_height
.fly:
    ld a, (iy + S_PHASE)
    inc a
    ld (iy + S_PHASE), a
    rra
    and 31
    ld hl, wave
.set_height:
    ld e, a
    ld d, 0
    add hl, de
    ld a, (iy + S_BASE_Y)
    sub (hl)
    ld (ix + E_Y), a
.patrol:
    ld a, (steps)
    rra
    ret c                       ; half the player's speed
    jr walk_enemy
.swing:
    ld l, (ix + E_X)            ; slow within 16 pixels of either end
    ld h, (ix + E_X + 1)
    push hl
    ld e, (ix + E_MIN)
    ld d, (ix + E_MIN + 1)
    or a
    sbc hl, de
    ld de, 16
    sbc hl, de
    pop de
    jr c, walk_enemy
    ld l, (ix + E_MAX)
    ld h, (ix + E_MAX + 1)
    or a
    sbc hl, de
    ld de, 16
    sbc hl, de
    jr c, walk_enemy
    call walk_enemy             ; and twice the speed in between
; IX = enemy. One step towards the end of its ground that it faces, or turn round there.
walk_enemy:
    ld l, (ix + E_X)
    ld h, (ix + E_X + 1)
    ld a, (ix + E_FACING)
    or a
    jr nz, .left
    ld e, (ix + E_MAX)
    ld d, (ix + E_MAX + 1)
    sbc hl, de
    jr z, .turn
    add hl, de
    inc hl
    inc hl
    jr .move
.left:
    ld e, (ix + E_MIN)
    ld d, (ix + E_MIN + 1)
    or a
    sbc hl, de
    jr z, .turn
    add hl, de
    dec hl
    dec hl
.move:
    ld (ix + E_X), l
    ld (ix + E_X + 1), h
    ret
.turn:
    ld a, (ix + E_MIN)          ; one with nowhere to go stands still
    cp (ix + E_MAX)
    jr nz, .can_turn
    ld a, (ix + E_MIN + 1)
    cp (ix + E_MAX + 1)
    ret z
.can_turn:
    ld a, (ix + E_FACING)
    xor 1
    ld (ix + E_FACING), a
    ret

; Height above where it was placed
HOP_EVERY       EQU 64
hop:            DB 0, 6, 11, 15, 18, 20, 21, 21, 20, 18, 15, 11, 6, 0
HOP_STEPS       EQU $ - hop
wave:           DB 0, 2, 3, 4, 6, 7, 7, 8, 8, 8, 7, 7, 6, 4, 3, 2
                DB 0, -2, -3, -4, -6, -7, -7, -8, -8, -8, -7, -7, -6, -4, -3, -2

next_spawn:     DB 0
slots:          DS ENEMY_COUNT * S_SIZE
spawn_awake:    DS SPAWN_COUNT
    ENDIF

    INCLUDE "player.asm"
    INCLUDE "combat.asm"
    IF HAS_BOSS
        INCLUDE "boss.asm"
    ENDIF

; ---------------------------------------------------------------------------
list_ptr:   DW display_list
steps:      DB 0

enemies:    DS ENEMY_COUNT * E_SIZE
    IF HAS_BOSS
BOSS        EQU enemies
BOSS_SLOT   EQU slots
BOSS_TOP    EQU enemies + E_SIZE
TOP_SLOT    EQU slots + S_SIZE
SHOT        EQU enemies + E_SIZE * 2
SHOT_SLOT   EQU slots + S_SIZE * 2
    ENDIF
player:     DW 0
            DB 0, 0, 0, 1
            DW player_frames, 0
            DB 0, 1
            DS 4
weapon:     DW 0
            DB 0, 0, 0, 0
    IF HAS_WEAPON
            DW weapon_frames, weapon_slash
    ELSE
            DW 0, 0
    ENDIF
            DB 0, 1
            DS 4

pending:    DS ENTITIES * P_SIZE
            DS 2                ; spare bytes for the interrupt routine
display_list:
            DS ENTITIES * (P_SIZE - 1 + 4)
player_cache:
            DS CACHE_SIZE
weapon_cache:
            DS CACHE_SIZE
