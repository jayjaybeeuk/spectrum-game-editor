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
title:
    TITLE_TEXT
TITLE_LENGTH EQU $ - title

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
show_title:
    IF HAS_PICTURE
        call restore_picture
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
        jr .release
.no_picture:
    ENDIF
    call show_name
    ld hl, start_text
    TEXT_AT 12, 6
    ld b, 20
    call print
    ld hl, keys_text
    TEXT_AT 18, 4
    ld b, 24
    call print
    TEXT_AT 20, 4
    ld b, 24
    call print
.release:                       ; a key still held from before does not count
    ld a, 0x7F
    in a, (254)
    rra
    jr nc, .release
    ld a, (has_ay)
    or a
    jr nz, .ay
    IF BEEPER_ROWS
        call play_beeper_tune
        xor a
        out (254), a
        ret
    ENDIF
.ay:
    ld a, TITLE_TUNE
    call start_tune
    ei
.wait:
    call update_sound
    halt
    halt
    ld a, 0x7F
    in a, (254)
    rra
    jr c, .wait
    jp go_quiet

MESSAGE_ROW EQU 23              ; over a title picture
start_text: DB "PRESS SPACE TO START"
keys_text:  DB "O P WALK     Q JUMP     "
            DB "A CROUCH     SPACE SLASH"
    ENDIF
    INCLUDE "picture.asm"
extra_code_end:
    ASSERT extra_code_end <= SOUND_DATA
