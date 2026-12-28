; Side-scrolling engine for the ZX Spectrum 48K/128K.
;
; Draws straight to the visible screen. Drawing starts just behind the beam and
; finishes before the beam comes round again, so there is no tearing and no
; back buffer. One step takes exactly two frames (25 fps).
;
;   frame 1  HALT -> patch_rows -> wait for beam -> render ...
;   frame 2  ... render -> game logic -> HALT

; Assembled twice: for a 48K, and with MACHINE_128 defined for a snapshot of a 128K.
; The code is the same. boot.asm then packs it for tape.

    IFDEF MACHINE_128
        DEVICE ZXSPECTRUM128
    ELSE
        DEVICE ZXSPECTRUM48
    ENDIF
    INCLUDE "format.inc"
    INCLUDE "levels.inc"
    INCLUDE "sprites.inc"
    INCLUDE "sound.inc"

ROM_FONT    EQU 0x3C00
SCREEN      EQU 0x4000
ATTRS       EQU 0x5800
HUD_ATTR    EQU 0x47            ; bright white on black
FRAME_ATTR  EQU 0x02            ; red on black

    MACRO TEXT_AT row, column
        ld de, SCREEN + ((row) & 0x18) * 256 + ((row) & 7) * 32 + (column)
    ENDM

    ORG IM2_TABLE
    DS 257, IM2_BYTE
stack_bottom:
    DS IM2_BYTE * 257 - $
stack_top:

; ---------------------------------------------------------------------------
; The renderer uses SP as a data pointer, so an interrupt pushes its return address
; into whatever SP points at. Put back what was there:
;   drawing the background  bytes about to be redrawn, or black columns: zero is right
;   reading sprite data     the pair just popped, which is still in DE
; The caller's stack is never used for anything else.
isr:
    ld (isr_hl), hl
    pop hl
    ld (isr_return + 1), hl
    ld (isr_sp), sp
    ld sp, isr_stack
    push af
    ld a, (isr_sp + 1)
    cp 0x5B
    ld hl, 0
    jr c, .on_screen
    ld h, d
    ld l, e
.on_screen:
    ld sp, (isr_sp)
    push hl
    ld sp, isr_stack - 2
    ld hl, frames
    inc (hl)
isr_sound:
    jp isr_done                 ; start sends a 128K to output_registers
isr_done:
    pop af
    ld sp, (isr_sp)
    ld hl, (isr_hl)
    ei
isr_return:
    jp 0

isr_hl:     DW 0
isr_sp:     DW 0
            DS 16
isr_stack:
frames:     DB 0

    ASSERT $ <= CODE_START

; ---------------------------------------------------------------------------
    ORG CODE_START
start:
    di
    ld sp, stack_top
    call load_game
loaded:                         ; snapshots begin here, with the first level in memory
    di
    ld sp, stack_top
    ld a, IM2_TABLE / 256
    ld i, a
    im 2
    ld a, (has_ay)
    or a
    jr z, .no_ay
    ld hl, output_registers
    ld (isr_sound + 1), hl
    ld a, BEAM_WAIT - AY_WAIT
    ld (beam_wait + 1), a
.no_ay:
    IF HAS_PLAYER
        call go_quiet
title_screen:
        call enter_score
        call show_title
title_done:
        di
        ld a, FIRST_LEVEL
        call need_level
        call draw_static
        call new_game
    ELSE
        call draw_static
        ld a, (LV_TUNE)
        call start_tune
    ENDIF
start_playing:
    ei

main_loop:
    call wait_frame
    call patch_rows             ; constant time
beam_wait:
    ld bc, BEAM_WAIT
.wait:
    dec bc
    ld a, b
    or c
    jr nz, .wait
    call render
    IF HAS_PLAYER
        call update_sprites     ; free to vary
        ld a, (restart_due)
        cp NEXT_LEVEL
        jr nc, leave_level
    ELSE
        call update_camera
    ENDIF
    call update_sound
    jr main_loop

    IF HAS_PLAYER
leave_level:
        push af
        call go_quiet
        pop af
        cp NEXT_LEVEL
        jr nz, title_screen
        ld a, (level_here)
        inc a
        call need_level
        call draw_static
        call next_level
        jr start_playing
    ENDIF

    INCLUDE "output.asm"

BEAM_WAIT   EQU 195             ; drawing starts just as the beam reaches the window

; ---------------------------------------------------------------------------
; Copy the visible part of the map into the "LD L,n" operands of the row code.
patch_rows:
    ld hl, (camera_x)
    ld a, l
    and 7
    add a, a
    add a, a                    ; (x & 7) / 2 * 8 pages
    add a, PAIRS / 256
    ld (pair_page), a
    srl h
    rr l
    srl h
    rr l
    srl h
    rr l
    ld c, l                     ; leftmost map column
    ; Colours only change when the view moves by a whole tile. Redrawing them
    ; takes about 8,000 T-states, so skip it otherwise.
    ld a, (drawn_column)
    sub l
    ld (colours_due), a
    ld a, l
    ld (drawn_column), a
row = 0
    DUP WIN_ROWS
        ld h, MAP / 256 + row
        ld l, c
col = 0
        DUP WIN_COLS
            ld a, (hl)
            ld (row_code + row * ROW_SIZE + OPERANDS + (WIN_COLS - 1 - col) / 2 * 7 + ((WIN_COLS - 1 - col) & 1) * 3), a
            IF col < WIN_COLS - 1
                inc l
            ENDIF
col = col + 1
        EDUP
row = row + 1
    EDUP
    ret

; ---------------------------------------------------------------------------
; HL = pair table entry, SP = screen, IX = right-hand end of the current line.
; The same unrolled line draws the colours (once, if due) and the pixels (8 times).
;
; A row's colours are drawn two rows after its pixels. Drawn first, the top rows would
; recolour the last picture while the beam is still showing it. The delay also lets
; sprites, which are due sooner, go ahead of the colours of the rows they stand in.
COLOUR_DELAY EQU 2

    MACRO DRAW_COLOURS which
        ld ix, ATTRS + (which) * 32 + WIN_LEFT + WIN_COLS
        ld h, PAIR_ATTRS / 256
        ld b, 1
        jp row_code + (which) * ROW_SIZE + LINE
    ENDM

    MACRO DRAW_LAST_COLOURS
row = WIN_ROWS - COLOUR_DELAY
        DUP COLOUR_DELAY
            ld iy, $ + 15       ; just past these five instructions
            DRAW_COLOURS row
row = row + 1
        EDUP
    ENDM

render:
    ld (render_sp + 1), sp
    ld a, (pair_page)
    ld c, a
    ld a, (colours_due)         ; A and C are kept throughout
row_code:
row = 0
    DUP WIN_ROWS
        IF row < COLOUR_DELAY
            jp row_code + row * ROW_SIZE + PIXELS
            DS LINE - 3
        ELSE
            or a
            jp z, row_code + row * ROW_SIZE + PIXELS
            IF row == WIN_ROWS - 1 && COLOUR_DELAY > 0
                ld iy, last_row
            ELSE
                ld iy, row_code + row * ROW_SIZE + PIXELS
            ENDIF
            DRAW_COLOURS row - COLOUR_DELAY
        ENDIF
        ld sp, ix
        DUP WIN_COLS / 2
            ld l, 0
            ld d, (hl)
            ld l, 0
            ld e, (hl)
            push de
        EDUP
        inc ixh
        inc h
        djnz row_code + row * ROW_SIZE + LINE
        jp (iy)
        ld ix, SCREEN + (row & 0x18) * 256 + (row & 7) * 32 + WIN_LEFT + WIN_COLS
        ld iy, row_code + (row + 1) * ROW_SIZE
        ld h, c
        ld b, 8
        jp row_code + row * ROW_SIZE + LINE
row = row + 1
    EDUP
after_rows:                     ; the last row, or its sprites, come back to here
    or a
    jp z, render_end
    DRAW_LAST_COLOURS
render_end:
render_sp:
    ld sp, 0
    ret

; The colours still to do before the bottom row. Only sprites standing in it are due
; sooner than they are, so with none there they go now.
last_row:
    IF HAS_PLAYER
        ld a, (row_used + WIN_ROWS - 1)
        or a
        ld a, c                 ; anything but 0: the colours are due
        jp nz, row_code + (WIN_ROWS - 1) * ROW_SIZE + PIXELS
    ENDIF
    DRAW_LAST_COLOURS
    xor a                       ; none left for after_rows
    jp row_code + (WIN_ROWS - 1) * ROW_SIZE + PIXELS

LINE        EQU 19                          ; offset of "ld sp,ix" in a row block
OPERANDS    EQU LINE + 3                    ; first "ld l,n" operand
PIXELS      EQU LINE + 2 + WIN_COLS / 2 * 7 + 7
NEXT        EQU PIXELS + 6                  ; operand of "ld iy,next row"
ROW_SIZE    EQU PIXELS + 14
    ASSERT after_rows - row_code == WIN_ROWS * ROW_SIZE

    IF HAS_PLAYER
        INCLUDE "sprites.asm"
    ELSE
; ---------------------------------------------------------------------------
; O and P scroll. Until one is pressed the room pans back and forth by itself.
update_camera:
    ld bc, 0xDFFE
    in a, (c)
    cpl
    and 3
    jr z, .no_key
    ld b, a
    xor a
    ld (auto_pan), a
    ld a, b
    rra                         ; P
    jr c, move_right
    jr move_left
.no_key:
    ld a, (auto_pan)
    or a
    ret z
    dec a
    jr nz, .auto_left
    call move_right
    ret nz
    ld a, 2
    ld (auto_pan), a
    ret
.auto_left:
    call move_left
    ret nz
    ld a, 1
    ld (auto_pan), a
    ret

; Both return Z when the camera is already at the edge.
move_right:
    ld hl, (camera_x)
    ld de, (LV_MAX_CAMERA_X)
    or a
    sbc hl, de
    ret z
    add hl, de
    ld de, SCROLL_STEP
    add hl, de
    ld (camera_x), hl
    or 1
    ret
move_left:
    ld hl, (camera_x)
    ld a, h
    or l
    ret z
    ld de, -SCROLL_STEP
    add hl, de
    ld (camera_x), hl
    or 1
    ret
    ENDIF

; ---------------------------------------------------------------------------
camera_x:   DW 0
pair_page:  DB PAIRS / 256
drawn_column: DB 0xFF           ; no real column, so the first drawing does the colours
colours_due: DB 0
    IF !HAS_PLAYER
auto_pan:   DB 1                ; 0 = off, 1 = right, 2 = left
    ENDIF
code_end:
    ASSERT code_end <= MAP

    ORG EXTRA_CODE
    INCLUDE "screens.asm"

    ORG LOW_CODE
    INCLUDE "levels.asm"
    INCLUDE "sound.asm"
    INCLUDE "scores.asm"
    INCLUDE "game.asm"

; ---------------------------------------------------------------------------
    ORG SOUND_DATA
sound_data:
    SOUND_TABLES
    IF PICTURE_KEPT
kept_picture:
        INCBIN "picture.zx0"
    ENDIF
    ASSERT $ <= LOW_CODE

    IFNDEF MACHINE_128
        SAVEBIN "low.bin", EXTRA_CODE, low_code_end - EXTRA_CODE
        SAVEBIN "code.bin", IM2_TABLE, code_end - IM2_TABLE
    ENDIF

; Snapshots also hold what would come from tape.
    ORG level_here
    DB FIRST_LEVEL
    FIRST_LEVEL_DATA
    IF HAS_PLAYER
        ORG SHARED
        INCBIN "shared.bin"
    ENDIF
    IFDEF MACHINE_128
        ORG has_ay
        DB 1
        BANK_DATA
        SLOT 3
        PAGE 0
        SAVESNA "game128.sna", loaded
    ELSE
        IF HAS_PICTURE && !PICTURE_KEPT
            ORG SCREEN
            INCBIN "picture.scr"
            ORG picture_there
            DB 1
        ENDIF
        SAVESNA "game.sna", loaded
    ENDIF
