; ---------------------------------------------------------------------------
; Setting up the screen, and the title screen. This goes where BASIC keeps its own
; variables and program, which are finished with once the game has been unpacked.

draw_static:
    xor a
    out (254), a
    ld hl, SCREEN
    ld de, SCREEN + 1
    ld bc, 6911
    ld (hl), a
    ldir
    ld hl, ATTRS + WIN_ROWS * 32
    ld de, ATTRS + WIN_ROWS * 32 + 1
    ld bc, (24 - WIN_ROWS) * 32 - 1
    ld (hl), HUD_ATTR
    ldir
    ld hl, ATTRS + (WIN_ROWS + 1) * 32
    ld b, 32
.rule_attr:
    ld (hl), FRAME_ATTR
    inc l
    djnz .rule_attr
    ld hl, SCREEN + ((WIN_ROWS + 1) & 0x18) * 256 + ((WIN_ROWS + 1) & 7) * 32 + 3 * 256
    ld b, 32
.rule:
    ld (hl), 0xFF
    inc h
    ld (hl), 0xFF
    dec h
    inc l
    djnz .rule
    IF HAS_PLAYER
        ld hl, score_text
        TEXT_AT SCORE_ROW, TEXT_LEFT
        ld b, 25
        call print
        ld hl, health_text
        TEXT_AT STATUS_ROW, TEXT_LEFT
        ld b, 6
        call print
        ld hl, armour_text
        TEXT_AT STATUS_ROW, ARMOUR_LEFT
        ld b, 6
        call print
        TEXT_AT STATUS_ROW, BAR_LEFT
        ld b, MAX_HEALTH
        call draw_bar
        IF HAS_BOSS
            ld a, (LV_BOSS)
            or a
            jr z, .no_boss
            ld b, a
            TEXT_AT BOSS_ROW, BAR_LEFT
            call draw_bar
            ld hl, boss_text
            TEXT_AT BOSS_ROW, TEXT_LEFT
            ld b, 4
            call print
.no_boss:
        ENDIF
        IF HAS_WEAPON
            ld hl, weapon_icon
            TEXT_AT STATUS_ROW, ICON_LEFT
            ld b, 8
.icon:
            push bc
            push de
            ld bc, 3
            ldir
            pop de
            inc d
            pop bc
            djnz .icon
        ENDIF
    ENDIF
    ld hl, LV_NAME
    TEXT_AT TITLE_ROW, TEXT_LEFT
    ld b, MESSAGE_LENGTH
    ASSERT MESSAGE_LENGTH == NAME_LENGTH
    ; fall through

; Print B characters from HL at screen address DE. Leaves both just past the end.
print:
    push bc
    push hl
    push de
    ld l, (hl)
    ld h, 0
    add hl, hl
    add hl, hl
    add hl, hl
    ld bc, ROM_FONT
    add hl, bc
    ld b, 8
.line:
    ld a, (hl)
    ld (de), a
    inc hl
    inc d
    djnz .line
    pop de
    pop hl
    pop bc
    inc hl
    inc e
    djnz print
    ret

    IF HAS_PLAYER
; Draw B cells of a bar at screen address DE. Their colours show how much of it is left.
draw_bar:
        push bc
        push de
        ld b, 6
.line:
        inc d
        ld a, 0x7E
        ld (de), a
        djnz .line
        pop de
        inc e
        pop bc
        djnz draw_bar
        ret
        IF HAS_BOSS
boss_text:  DB "BOSS"
        ENDIF
    ENDIF

MESSAGE_LENGTH EQU 28
; The title screen, for draw_page below
name_page:
    DB 0
    DB 6, 0x46, (32 - TITLE_LENGTH) / 2, TITLE_LENGTH
title:
    TITLE_TEXT
TITLE_LENGTH EQU $ - title
    IF HAS_PLAYER
        DB 12, HUD_ATTR, 6, 20
start_text: DB "PRESS SPACE TO START"
        DB 18, HUD_ATTR, 4, 19, "O P WALK     Q JUMP"
        DB 20, HUD_ATTR, 4, 24, "A CROUCH     SPACE SLASH"
        DB 22, HUD_ATTR, 1, 29, "KEMPSTON OR SINCLAIR JOYSTICK"
        DB 0xFF
    ENDIF

; ---------------------------------------------------------------------------
; A 128K has other memory to page in at 0xC000. A 48K, or a 128K in 48K mode, does not.
find_machine:
    ld bc, 0x7FFD
    ld hl, 0xC000
    ld a, ROM_BANK
    out (c), a
    ld e, (hl)
    ld a, ROM_BANK | 4
    out (c), a
    ld a, e
    cpl
    ld (hl), a
    ld a, ROM_BANK
    out (c), a
    ld a, (hl)
    ld (hl), e
    cp e
    ld a, 1
    jr z, .paged
    xor a
.paged:
    ld (has_ay), a
    ret

; ---------------------------------------------------------------------------
clear_screen:
    xor a
    out (254), a
    ld hl, SCREEN
    ld de, SCREEN + 1
    ld bc, 6144
    ld (hl), a
    ldir
    ld (hl), HUD_ATTR
    ld bc, 767
    ldir
    ret

; The game's name on an empty screen
show_name:
    call clear_screen
    ld hl, ATTRS + 6 * 32       ; in yellow
    ld b, 32
.colour:
    ld (hl), 0x46
    inc l
    djnz .colour
    ld hl, title
    TEXT_AT 6, (32 - TITLE_LENGTH) / 2
    ld b, TITLE_LENGTH
    jp print

    IF HAS_PLAYER
; ---------------------------------------------------------------------------
; The title screen and the table take turns until SPACE is pressed. Each is drawn from the top down, a row
; at a time. On a 128K that takes a second, with the music worked out in between.
PAGE_STEPS  EQU 200             ; 8 seconds

; What is on a page: one of these, then for each row with text its row, colour, column, length and characters
PAGE_TEXT   EQU 0
PAGE_SCORES EQU 1               ; text and the table
PAGE_PICTURE EQU 2              ; a copy of the picture, and nothing else
NO_MORE     EQU 0xFF

scores_page:
    DB PAGE_SCORES
    DB 2, 0x46, 10, 11, "HIGH SCORES"
    DB 22, HUD_ATTR, 6, 20, "PRESS SPACE TO START"
    DB NO_MORE
entry_page:
    DB PAGE_SCORES
    DB 2, 0x46, 8, 16, "A NEW HIGH SCORE"
    DB 21, HUD_ATTR, 3, 25, "TYPE INITIALS, THEN ENTER"
    DB 23, HUD_ATTR, 3, 25, "OR JOYSTICK: UP DOWN FIRE"
    DB NO_MORE

; Called after enter_score, with interrupts off, and returns that way.
show_title:
    xor a
    ld (page_shown), a
    call main_page
    IF HAS_PICTURE
        ld a, (has_ay)          ; a 128K copies the picture over the tiles, and gets those from their bank again later
        or a
        jr z, .release
        ld hl, SCREEN
        ld de, PAIRS
        ld bc, 6912
        ldir
        ld a, NO_LEVEL
        ld (level_here), a
    ENDIF
.release:                       ; a key still held from before does not count
    call read_fire
    jr nc, .release
    ld a, (has_ay)
    IF BEEPER_ROWS
        ld hl, beeper_tune
        ld (beeper_at), hl
        or a
        jr z, .page
    ENDIF
    ld (page_waits), a
    ld a, TITLE_TUNE
    call start_tune
    ei
.page:
    ld a, PAGE_STEPS
    ld (page_left), a
.wait:
    IF BEEPER_ROWS
        ld a, (has_ay)
        or a
        jr nz, .music
        call play_beeper_tune
        xor a
        out (254), a
        call read_fire
        jr c, .turn
        jp go_quiet
.music:
    ENDIF
    call title_step
    jp nc, go_quiet
    ld hl, page_left
    dec (hl)
    jr nz, .wait
.turn:
    IF HAS_PICTURE && !PICTURE_KEPT
        ld a, (pages_turn)
        or a
        jp z, .page
    ENDIF
    ld hl, page_shown
    ld a, (hl)
    xor 1
    ld (hl), a
    ld hl, scores_page
    jr nz, .draw
    IF HAS_PICTURE
        ld a, (has_ay)
        or a
        ld hl, picture_page
        jr nz, .draw
    ENDIF
    call main_page
    jr .drawn
.draw:
    call draw_page
.drawn:
    jp c, .page
    jp go_quiet

; Play two frames of music. Returns carry unless SPACE is pressed.
title_step:
    call update_sound
    halt
    halt
    jp read_fire

; HL = page. Returns carry unless SPACE is pressed on the way.
draw_page:
    ld a, (hl)
    inc hl
    ld (page_kind), a
    ld (page_next), hl
    ld c, 0
.row:
    push bc
    call draw_line
    ld a, (page_waits)
    or a
    scf
    call nz, title_step
    pop bc
    ret nc
    inc c
    ld a, c
    cp 24
    jr nz, .row
    scf
    ret

; C = row
draw_line:
    IF HAS_PICTURE
        ld a, (page_kind)
        cp PAGE_PICTURE
        jp z, copy_line
    ENDIF
    ld hl, line_text
    ld b, 32
.blank:
    ld (hl), ' '
    inc hl
    djnz .blank
    ld b, HUD_ATTR
    ld hl, (page_next)
    ld a, (hl)
    cp c
    jr z, .text
    ld a, (page_kind)
    or a
    jr z, .draw
    ld a, c
    sub FIRST_ROW
    cp TABLE_SIZE * 2
    jr nc, .draw
    srl a
    jr c, .draw
    ld b, 0x45                  ; cyan
    ld hl, new_place
    cp (hl)
    jr nz, .old
    inc b                       ; yellow
.old:
    ld hl, high_scores - ENTRY
    ld de, ENTRY
    inc a
    push af
.find:
    add hl, de
    dec a
    jr nz, .find
    pop af
    add a, '0'
    ld (line_text + 8), a
    ld de, line_text + 11
    push bc
    ld bc, ENTRY
    ldir
    pop bc
    jr .draw
.text:
    inc hl
    ld b, (hl)
    inc hl
    push bc
    ld a, (hl)
    add a, low line_text
    ld e, a
    ld d, high line_text
    ASSERT low line_text + 32 <= 256
    inc hl
    ld c, (hl)
    ld b, 0
    inc hl
    ldir
    ld (page_next), hl
    pop bc
; B = colour, C = row
.draw:
    call line_at
    ex de, hl
    ld a, 32
    push hl
.colour:
    ld (hl), b
    inc l
    dec a
    jr nz, .colour
    pop hl
    ld e, l
    ld a, c
    and 0x18
    or SCREEN / 256
    ld d, a
    ld hl, line_text
    ld b, 32
    jp print

; C = row. Returns where its colours are in DE.
line_at:
    ld a, c
    rrca
    rrca
    rrca
    ld e, a
    and 3
    or ATTRS / 256
    ld d, a
    ld a, e
    and 0xE0
    ld e, a
    ret

page_kind:  DB 0
page_next:  DW 0
page_shown: DB 0                ; 1 = the scores
page_waits: DB 0                ; 1 = keep the music going while drawing
page_left:  DB 0                ; steps, of two frames
    IF HAS_PICTURE && !PICTURE_KEPT
pages_turn: DB 0                ; 0 = a 48K must keep the picture on the screen, as it has no other copy
    ENDIF
line_text   EQU stack_bottom    ; the far end of the stack, which nothing here comes near
    ASSERT stack_top - stack_bottom >= 128

; ---------------------------------------------------------------------------
; The page that takes turns with the scores: the picture if there is one, or else the name and keys.
; Returns carry unless SPACE is pressed on the way.
main_page:
    IF HAS_PICTURE
        call restore_picture
        IF !PICTURE_KEPT
            ld a, 1
            jr c, .turns
            ld a, (has_ay)
.turns:
            ld (pages_turn), a
        ENDIF
        jr c, .no_picture
        IF PICTURE_MESSAGE
            ld hl, ATTRS + MESSAGE_ROW * 32 + 6
            ld b, 20
            call clear_colours
            ld hl, start_text
            TEXT_AT MESSAGE_ROW, 6
            ld b, 20
            call print
        ELSE
            xor a
            ld (picture_there), a   ; it is about to be drawn over
        ENDIF
        scf
        ret
.no_picture:
    ENDIF
    ld hl, name_page
    jp draw_page
MESSAGE_ROW EQU 23              ; over a title picture

    IF HAS_PICTURE
picture_page: DB PAGE_PICTURE
; C = row. Copies it from where show_title put the picture.
copy_line:
        call line_at
        call .copy
        ld a, c
        and 0x18
        or SCREEN / 256
        ld d, a
        ld a, 8
.line:
        push af
        call .copy
        pop af
        inc d
        dec a
        jr nz, .line
        ret
.copy:
        push bc
        push de
        ld h, d
        ld l, e
        set 7, h                ; from SCREEN to PAIRS
        res 6, h
        ASSERT PAIRS - SCREEN == 0x4000
        ld bc, 32
        ldir
        pop de
        pop bc
        ret
    ENDIF
    ENDIF
    IF HAS_PLAYER
; Best first. Kept as they are shown.
high_scores:
    DB "REX  0008000"
    DB "AXE  0006000"
    DB "ZOE  0005000"
    DB "KIT  0004000"
    DB "BOB  0003000"
    DB "SAM  0002000"
    DB "JOY  0001000"
    DB "MUD  0000500"
    ASSERT $ - high_scores == TABLE_SIZE * ENTRY
new_entry:
    DB "---  0000000"
new_place:  DB TABLE_SIZE       ; of the last game's entry. TABLE_SIZE = it is not in the table

        INCLUDE "controls.asm"
    ENDIF
    INCLUDE "picture.asm"
extra_code_end:
    ASSERT extra_code_end <= SOUND_DATA
