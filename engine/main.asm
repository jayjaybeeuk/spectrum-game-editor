; Side-scrolling engine for the ZX Spectrum 48K/128K.
;
; Draws straight to the visible screen. Drawing starts just behind the beam and
; finishes before the beam comes round again, so there is no tearing and no
; back buffer. One step takes exactly two frames (25 fps).
;
;   frame 1  HALT -> patch_rows -> wait for beam -> render ...
;   frame 2  ... render -> game logic -> HALT

    DEVICE ZXSPECTRUM48
    INCLUDE "format.inc"
    INCLUDE "sprites.inc"

ROM_FONT    EQU 0x3C00
SCREEN      EQU 0x4000
ATTRS       EQU 0x5800
HUD_ATTR    EQU 0x47            ; bright white on black
FRAME_ATTR  EQU 0x02            ; red on black

    ORG PAIRS
    INCBIN "pairs.bin"
    ORG PAIR_ATTRS
    INCBIN "attrs.bin"
    ORG PAIR_FLAGS
    INCBIN "flags.bin"
    ORG MAP
    INCBIN "map.bin"
    ASSERT $ == SPRITES
    IF HAS_PLAYER
        SPRITE_DATA
    ENDIF
data_end:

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
    ld a, IM2_TABLE / 256
    ld i, a
    im 2
    call draw_static
    IF HAS_PLAYER
        call start_level
    ENDIF
    ei

main_loop:
    halt
    call patch_rows             ; constant time
    ld bc, BEAM_WAIT
.wait:
    dec bc
    ld a, b
    or c
    jr nz, .wait
    call render
    IF HAS_PLAYER
        call update_sprites     ; free to vary
    ELSE
        call update_camera
    ENDIF
    jr main_loop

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
    ld de, MAX_CAMERA_X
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

    IF HAS_PLAYER
        INCLUDE "sprites.asm"
    ENDIF

; ---------------------------------------------------------------------------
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
    ld hl, title
    ld de, SCREEN + 0x1000 + 2 * 32 + 4     ; row 18
    ld b, title_end - title
    ; fall through

; Print B characters from HL at screen address DE.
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

; Messages appear a few characters at a time, because printing is slow.
CHARS_PER_STEP EQU 4
show_message:
    ld hl, complete
    jr message
clear_message:
    ld hl, blank
message:
    ld (message_text), hl
    ld hl, SCREEN + 0x1000 + 4 * 32 + 4     ; row 20
    ld (message_at), hl
    ld a, (blank - complete) / CHARS_PER_STEP
    ld (message_left), a
    ret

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
    ASSERT (blank - complete) % CHARS_PER_STEP == 0

complete:   DB "LEVEL COMPLETE - PRESS SPACE"
blank:      DS $ - complete, ' '
title:      TITLE_TEXT
title_end:
camera_x:   DW 0
pair_page:  DB PAIRS / 256
drawn_column: DB 0xFF           ; no real column, so the first drawing does the colours
colours_due: DB 0
auto_pan:   DB 1                ; 0 = off, 1 = right, 2 = left
code_end:
    ASSERT code_end <= MAP

; ---------------------------------------------------------------------------
; 10 CLEAR VAL "32767": LOAD ""CODE : RANDOMIZE USR VAL "start"
    ORG 0x6000
loader:
    DB 0, 10
    DW loader_line_end - loader_line
loader_line:
    DB 0xFD, 0xB0, "\"32767\":", 0xEF, "\"\"", 0xAF, ":"
    DB 0xF9, 0xC0, 0xB0, "\""
    DB '0' + start / 10000, '0' + start / 1000 % 10, '0' + start / 100 % 10, '0' + start / 10 % 10, '0' + start % 10
    DB "\"", 13
loader_line_end:

    EMPTYTAP "game.tap"
    SAVETAP "game.tap", BASIC, "loader", loader, loader_line_end - loader, 10
    SAVETAP "game.tap", CODE, "game", PAIRS, data_end - PAIRS
    ORG 0x6000
    DS loader_line_end - loader, 0
    SAVESNA "game.sna", start
