; ---------------------------------------------------------------------------
; Code that seldom runs, or only for a moment: the status display, messages, lives,
; restarts and changes to the map. It sits in the memory the screen chip slows down.

SCORE_ROW   EQU 17
STATUS_ROW  EQU 19
TITLE_ROW   EQU 21
BOSS_ROW    EQU 23
TEXT_LEFT   EQU 4
BAR_LEFT    EQU 11
ARMOUR_LEFT EQU 20
ICON_LEFT   EQU 27

    IF HAS_PLAYER
complete_text: DB "LEVEL COMPLETE - PRESS SPACE"
won_text:      DB " YOU HAVE WON - PRESS SPACE "
over_text:     DB "  GAME OVER - PRESS SPACE   "
score_text:    DB "SCORE 0000000     LIVES  "
health_text:   DB "HEALTH"
armour_text:   DB "ARMOUR"
    ASSERT won_text - complete_text == MESSAGE_LENGTH && over_text - won_text == MESSAGE_LENGTH && score_text - over_text == MESSAGE_LENGTH

; ---------------------------------------------------------------------------
; Messages appear a few characters at a time, because printing is slow.
CHARS_PER_STEP EQU 4
    ASSERT MESSAGE_LENGTH % CHARS_PER_STEP == 0

; HL = MESSAGE_LENGTH characters to put in place of the level's name.
show_message:
    ld (message_text), hl
    TEXT_AT TITLE_ROW, TEXT_LEFT
    ld (message_at), de
    ld a, MESSAGE_LENGTH / CHARS_PER_STEP
    ld (message_left), a
    ret

; The player has won the level.
level_complete:
    ld a, (game_state)
    or a
    ret nz
    ld a, COMPLETE
    ld (game_state), a
    ld a, 1
    ld (player + E_KIND), a
    ld a, SFX_COMPLETE
    call play_sound
    xor a
    call start_tune
    call is_last_level
    ld hl, complete_text
    jr nz, end_message
    ld hl, won_text
; The same for a message that waits for SPACE.
end_message:
    ld a, MESSAGE_STEPS
    ld (state_timer), a
    jr show_message

print_message:
    ld a, (message_left)
    or a
    ret z
    dec a
    ld (message_left), a
    ld hl, (message_text)
    ld de, (message_at)
    ld b, CHARS_PER_STEP
    call print
    ld (message_text), hl
    ld (message_at), de
    ret

message_text: DW 0
message_at:   DW 0
message_left: DB 0

; ---------------------------------------------------------------------------
; The status display. Each part is redrawn only when it changes, one part a step.
SCORE_DUE   EQU 7               ; one bit for each pair of digits
LIVES_DUE   EQU 8
BARS_DUE    EQU 16
BOSS_DUE    EQU 32

update_status:
    ld hl, status_due
    ld a, (hl)
    or a
    ret z
    ld c, a
    dec a
    and c                       ; the lowest bit set is the part to draw
    ld (hl), a
    xor c
    cp BARS_DUE
    jr z, .bars
    IF HAS_BOSS
        jp nc, show_boss_health
    ENDIF
    cp LIVES_DUE
    jr z, .lives
    TEXT_AT SCORE_ROW, TEXT_LEFT + 10
    ld hl, score
    rra
    jr c, .digits
    TEXT_AT SCORE_ROW, TEXT_LEFT + 8
    inc hl
    rra
    jr c, .digits
    TEXT_AT SCORE_ROW, TEXT_LEFT + 6
    inc hl
.digits:
    ld a, (hl)
    ld hl, digits + 1
    ld c, a
    and 15
    add a, '0'
    ld (hl), a
    dec hl
    ld a, c
    rrca
    rrca
    rrca
    rrca
    and 15
    add a, '0'
    ld (hl), a
    ld b, 2
    jp print
.lives:
    ld a, (lives)
    add a, '0'
    ld hl, digits
    ld (hl), a
    TEXT_AT SCORE_ROW, TEXT_LEFT + 24
    ld b, 1
    jp print
.bars:
    ld hl, ATTRS + STATUS_ROW * 32 + BAR_LEFT
    ld a, (health)
    ld c, a
    ld b, MAX_HEALTH
.cell:
    ld (hl), 0x44               ; green
    ld a, c
    or a
    jr z, .empty
    dec c
    jr .next
.empty:
    ld (hl), 0x01               ; dark blue
.next:
    inc l
    djnz .cell
    ld a, (armour)
    or a
    ld a, 0x01
    jr z, .no_armour
    ld a, 0x45                  ; cyan
.no_armour:
    ld hl, ATTRS + STATUS_ROW * 32 + ARMOUR_LEFT
    ld b, 6
.armour_cell:
    ld (hl), a
    inc l
    djnz .armour_cell
    ld a, (weapon_power)
    dec a
    ld a, HUD_ATTR
    jr z, .plain_weapon
    ld a, 0x46                  ; yellow
.plain_weapon:
    ld hl, ATTRS + STATUS_ROW * 32 + ICON_LEFT
    ld (hl), a
    inc l
    ld (hl), a
    inc l
    ld (hl), a
    ret

    IF HAS_BOSS
show_boss_health:
        ld a, (LV_BOSS)
        or a
        ret z
        ld b, a
        ld a, (slots + S_HEALTH)
        ld c, a
        ld hl, ATTRS + BOSS_ROW * 32 + BAR_LEFT
.cell:
        ld (hl), 0x42           ; red
        ld a, c
        or a
        jr z, .empty
        dec c
        jr .next
.empty:
        ld (hl), 0x01           ; dark blue
.next:
        inc l
        djnz .cell
        ret
    ENDIF

digits:     DB "00"

; A = points to add, in tens, as two decimal digits.
add_score:
    ld hl, score
    add a, (hl)
    daa
    ld (hl), a
    inc hl
    ld a, (hl)
    adc a, 0
    daa
    ld (hl), a
    inc hl
    ld a, (hl)
    adc a, 0
    daa
    ld (hl), a
    ld a, SCORE_DUE
status_changed:
    ld hl, status_due
    or (hl)
    ld (hl), a
    ret

; ---------------------------------------------------------------------------
MAX_HEALTH      EQU 8
START_LIVES     EQU 3
MAX_LIVES       EQU 9
FULL_ARMOUR     EQU 4           ; hits it takes before it is gone
POTION_HEALTH   EQU 4
HAZARD_DAMAGE   EQU 2
SAFE_STEPS      EQU 40          ; time after being hurt when nothing else hurts
DYING_STEPS     EQU 30
MESSAGE_STEPS   EQU 20          ; before SPACE goes on from the end of a level or game

; What is happening
PLAYING     EQU 0
DYING       EQU 1
COMPLETE    EQU 2
GAME_OVER   EQU 3

; A = damage. The caller checks player_safe.
hurt_player:
    ld b, a
    ld a, SFX_HURT
    call play_sound
    ld a, SAFE_STEPS
    ld (player_safe), a
    ld a, BARS_DUE
    call status_changed
    ld hl, armour
    ld a, (hl)
    or a
    jr z, .no_armour
    dec (hl)
    ret
.no_armour:
    ld hl, health
    ld a, (hl)
    sub b
    jr nc, .survived
    xor a
.survived:
    ld (hl), a
    ret nz
lose_life:
    ld a, (game_state)
    or a
    ret nz
    ld (weapon + E_KIND), a
    ld (health), a
    inc a
    ld (game_state), a          ; DYING
    ld a, DYING_STEPS
    ld (state_timer), a
    ld a, SFX_LOSE_LIFE
    call play_sound
    ld hl, lives
    dec (hl)
    ld a, LIVES_DUE | BARS_DUE
    jr status_changed

; ---------------------------------------------------------------------------
; What restart_due asks for, besides 1 = this level again
NEXT_LEVEL  EQU 2
TO_TITLE    EQU 3

; Returns Z if there are no more levels.
is_last_level:
    ld a, (level_here)
    cp LEVEL_COUNT - 1
    ret

new_game:
    ld hl, 0
    ld (score), hl
    xor a
    ld (score + 2), a
    ld a, START_LIVES
    ld (lives), a
    jr enter_level

; What the player has found goes along to the next level.
next_level:
    ld hl, (armour)             ; and weapon_power
    push hl
    call enter_level
    pop hl
    ld (armour), hl
    ret

enter_level:
    ld a, (LV_TUNE)
    call start_tune
    ld a, SCORE_DUE | LIVES_DUE | BARS_DUE | BOSS_DUE
    ld (status_due), a
    xor a
    ld (message_left), a
    IF PICKUP_CELLS
        ld hl, pickup_log_end
        ld de, pickup_log
        call restore_cells
    ENDIF
    ; fall through

; Put everything but the score, lives and pickups back where the level starts.
start_level:
    IF CRUMBLE_CELLS
        ld hl, crumble_log_end
        ld de, crumble_log
        call restore_cells
        ld hl, crumbling
        ld b, CRUMBLING_AT_ONCE * 3
.clear:
        ld (hl), 0
        inc hl
        djnz .clear
    ENDIF
    ld a, 0xFF
    ld (drawn_column), a
    ld ix, player
    ld hl, (LV_START_X)
    ld (player + E_X), hl
    ld a, (LV_START_Y)
    ld (ix + E_Y), a
    ld (ix + E_FACING), 0
    ld (ix + E_KIND), 1
    ld hl, player_idle
    call play_animation
    xor a
    ld (weapon + E_KIND), a
    ld (player_mode), a
    ld (game_state), a
    ld (restart_due), a
    ld (armour), a
    ld (player_safe), a
    inc a
    ld (weapon_power), a
    ld a, MAX_HEALTH
    ld (health), a
    ld a, BARS_DUE | BOSS_DUE
    call status_changed
    ld a, 0xFF
    ld (last_keys), a           ; a key still held does not act at once
    call move_camera
    IF ENEMY_COUNT
        ld ix, enemies
        ld b, ENEMY_COUNT
        ld de, E_SIZE
.sleep:
        ld (ix + E_KIND), 0
        add ix, de
        djnz .sleep
        ld hl, spawn_awake
        ld b, SPAWN_COUNT
.unmark:
        ld (hl), 0
        inc hl
        djnz .unmark
        ld a, 255               ; begin with the first
        ld (next_spawn), a
        ld a, (LV_SPAWNS)
        ld b, a
        or a
        jr nz, .wake
        ld a, 2                 ; none in this level: the first never wakes
        ld (spawn_awake), a
        jr .no_enemies
.wake:
        push bc
        ld a, 1                 ; even if they are in view
        call wake_next_enemy
        pop bc
        djnz .wake
        IF HAS_BOSS
            ld a, (LV_BOSS)
            or a
            jr z, .no_enemies
            xor a
            ld (SHOT + E_KIND), a   ; not thrown yet
        ENDIF
.no_enemies:
    ENDIF
    jp build_display_list

; ---------------------------------------------------------------------------
; Leaves out the lines above the top. Only for sprites from the cache, 3 or 4 bytes wide.
; E = first line, below 0. D = height, B = width, C = column and IY = pending record, as above.
; Changes them, with B choosing one of the routines for clipped sprites. Keeps A.
clip_top:
    push af
    ld a, d
    add a, e
    ld d, a                     ; lines left to draw
    xor a
    sub e
    ld e, a                     ; lines to leave out
    add a, a
    add a, e
    bit 2, b
    jr z, .three
    add a, e
.three:
    add a, a                    ; a mask and pixels for each byte
    sub 2
    add a, (iy + 5)
    ld (iy + 5), a
    jr nc, .same_page
    inc (iy + 6)
.same_page:
    bit 0, e
    ld e, 0
    jr z, .rightwards
    ld a, c                     ; start from the other end of the line
    add a, b
    dec a
    ld c, a
    inc b
    inc b
.rightwards:
    inc b
    inc b
    pop af
    ret

; ---------------------------------------------------------------------------
    IF ENEMY_COUNT
; IX = enemy, IY = its slot
hit_enemy:
    IF HAS_BOSS
        ld a, (iy + S_BEHAVIOUR)
        cp DOES_BOSS
        jp nc, hit_boss
    ENDIF
    ld a, (weapon_power)
    ld c, a
    ld a, (iy + S_HEALTH)
    sub c
    jr c, .beaten
    jr z, .beaten
    ld (iy + S_HEALTH), a
    ld (iy + S_BLINK), HIT_STEPS
    ld a, SFX_HIT_ENEMY
    jp play_sound
.beaten:
    ld a, SFX_BEAT_ENEMY
    call play_sound
    ld (ix + E_KIND), 0
    ld e, (iy + S_SPAWN)
    ld d, 0
    ld hl, spawn_awake
    add hl, de
    ld (hl), 2                  ; neither asleep nor awake: gone until the level restarts
    ld a, (iy + S_POINTS)
    jp add_score
    ENDIF

; ---------------------------------------------------------------------------
; Once the game is running, BASIC's memory holds the lists of tiles taken off the map.
LOGS        EQU 0x5B00
    ASSERT LOGS + (CRUMBLE_CELLS + PICKUP_CELLS) * 4 <= EXTRA_CODE

; Taking tiles off the map. The map holds pairs of tiles, so the cell and the one
; to its left both change. The studio lists what each pair becomes.
    IF CRUMBLE_CELLS + PICKUP_CELLS

; B = line, C = pixels across the player. Returns the map cell in HL.
player_cell:
    ld l, (ix + E_X)
    ld h, (ix + E_X + 1)
    ld d, 0
    ld e, c
    add hl, de
    srl h
    rr l
    srl h
    rr l
    srl h
    rr l
    ld a, b
    rrca
    rrca
    rrca
    and 31
    add a, MAP / 256
    ld h, a
    ret

; A = pair, HL = list, B = its length. Returns the new pair in A and what was picked up in C.
find_change:
    cp (hl)
    inc hl
    jr z, .found
    inc hl
    inc hl
    djnz find_change
    ret
.found:
    ld a, (hl)
    inc hl
    ld c, (hl)
    ret

; HL = map cell, DE = log pointer. Returns what was picked up in C.
; Each log entry is the cell's address, its pair and the pair to its left.
remove_cell:
    push de
    ex de, hl
    ld a, (hl)
    inc hl
    ld h, (hl)
    ld l, a
    ex de, hl                   ; HL = cell, DE = log
    ld a, l
    ld (de), a
    inc de
    ld a, h
    ld (de), a
    inc de
    ld a, (hl)
    ld (de), a
    inc de
    push hl
    ld hl, (LV_LEFT_LIST)
    ld bc, (LV_LEFT_CHANGES - 1) ; into B
    ld c, 0
    call find_change
    pop hl
    ld (hl), a
    push bc
    ld a, l
    or a
    jr z, .edge
    dec l
    ld a, (hl)
    ld (de), a
    push hl
    ld hl, (LV_RIGHT_LIST)
    ld bc, (LV_RIGHT_CHANGES - 1)
    call find_change
    pop hl
    ld (hl), a
.edge:
    inc de
    pop bc
    pop hl
    ld (hl), e
    inc hl
    ld (hl), d
    ld a, 0xFF                  ; no real column, so the colours are redrawn
    ld (drawn_column), a
    ret

; HL = log pointer, DE = start of the log. Undoes the changes, latest first.
restore_cells:
    ld c, (hl)
    inc hl
    ld b, (hl)
    dec hl
    ld a, c
    cp e
    jr nz, .undo
    ld a, b
    cp d
    ret z
.undo:
    push de
    push hl
    ld h, b
    ld l, c
    dec hl
    ld d, (hl)
    dec hl
    ld e, (hl)
    dec hl
    ld b, (hl)
    dec hl
    ld c, (hl)
    ld a, e
    ld (bc), a
    ld a, c
    or a
    jr z, .edge
    dec c
    ld a, d
    ld (bc), a
.edge:
    ex de, hl
    pop hl
    ld (hl), e
    inc hl
    ld (hl), d
    dec hl
    pop de
    jr restore_cells
    ENDIF

    IF CRUMBLE_CELLS
CRUMBLE_STEPS       EQU 12
CRUMBLING_AT_ONCE   EQU 8

; HL = map cell that has been stepped on. Starts its countdown, if it has none and there is room.
start_crumbling:
    ex de, hl
    ld hl, crumbling
    ld bc, CRUMBLING_AT_ONCE * 256
.look:
    ld a, (hl)
    or a
    jr z, .next
    inc hl
    ld a, (hl)
    inc hl
    cp e
    jr nz, .other
    ld a, (hl)
    cp d
    ret z                       ; already on its way
.other:
    dec hl
    dec hl
.next:
    inc hl
    inc hl
    inc hl
    djnz .look
    ld hl, crumbling
    ld b, CRUMBLING_AT_ONCE
.find_room:
    ld a, (hl)
    or a
    jr z, .add
    inc hl
    inc hl
    inc hl
    djnz .find_room
    ret
.add:
    ld (hl), CRUMBLE_STEPS
    inc hl
    ld (hl), e
    inc hl
    ld (hl), d
    ret

; HL = second byte of an entry whose time is up. Keeps HL and BC.
crumble_now:
    ld a, SFX_CRUMBLE
    call play_sound
    push hl
    push bc
    ld e, (hl)
    inc hl
    ld d, (hl)
    ex de, hl
    ld de, crumble_log_end
    call remove_cell
    pop bc
    pop hl
    ret

crumbling:          DS CRUMBLING_AT_ONCE * 3    ; steps left (0 = unused), map cell
crumble_log_end:    DW crumble_log
crumble_log         EQU LOGS
    ENDIF

    IF PICKUP_CELLS
; B = line, C = pixels across the player, where there is something to pick up.
take_pickup:
    ld a, SFX_PICKUP
    call play_sound
    call player_cell
    ld de, pickup_log_end
    call remove_cell
    ld a, LIVES_DUE | BARS_DUE
    call status_changed
    ld a, c
    cp PICKUP_POTION
    jr z, .potion
    cp PICKUP_ARMOUR
    jr z, .armour
    cp PICKUP_WEAPON
    jr z, .weapon
    cp PICKUP_LIFE
    jr z, .life
    ld a, 0x50                  ; treasure: 500
    jp add_score
.potion:
    ld a, (health)
    add a, POTION_HEALTH
    cp MAX_HEALTH
    jr c, .set_health
    ld a, MAX_HEALTH
.set_health:
    ld (health), a
    ret
.armour:
    ld a, FULL_ARMOUR
    ld (armour), a
    ret
.weapon:
    ld a, 2
    ld (weapon_power), a
    ret
.life:
    ld hl, lives
    ld a, (hl)
    cp MAX_LIVES
    ret nc
    inc (hl)
    ret

pickup_log_end:     DW pickup_log
pickup_log          EQU LOGS + CRUMBLE_CELLS * 4
    ENDIF

game_state:     DB 0
state_timer:    DB 0
restart_due:    DB 0            ; 1 = the level, or NEXT_LEVEL or TO_TITLE
status_due:     DB 0
score:          DB 0, 0, 0      ; in tens, two digits a byte, lowest first
lives:          DB 0
health:         DB 0
armour:         DB 0
weapon_power:   DB 1
player_safe:    DB 0
    ENDIF

low_code_end:
    ASSERT low_code_end <= PAIRS
