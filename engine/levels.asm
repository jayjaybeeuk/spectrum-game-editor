; ---------------------------------------------------------------------------
; Loading levels. Each is two packed blocks: the map with everything after it, and the
; tiles. They are put where they can be unpacked over themselves.
;
; On a 48K they come from tape each time. A 128K reads the whole tape into its other memory
; banks at the start, and copies a level out of there when it is needed.
;
; Everything here runs with interrupts off.

; Tables, written by the studio: flag on tape, bank, address there (2), length (2)
; and, for levels, where it goes before it is unpacked (2)
T_FLAG      EQU 0
T_BANK      EQU 1               ; 0 = a tune that did not load
T_ADDRESS   EQU 2
T_LENGTH    EQU 4
T_PLACE     EQU 6
TUNE_ENTRY  EQU 6
LEVEL_ENTRY EQU 8

NO_LEVEL    EQU 0xFF
PROMPT_NONE EQU 0
PROMPT_PLAY EQU 1
PROMPT_REWIND EQU 2
PROMPT_ERROR EQU 3
PROMPT_MUSIC EQU 4
PROMPT_LENGTH EQU 24
PROMPT_ROW  EQU 15

; The tape's own program jumps here, to the first byte of the slow code.
from_tape:
    ld sp, stack_top
    IF HAS_PLAYER
        ld hl, PAIRS
        ld de, SHARED
        call unpack
    ENDIF
    jp start

; Called once, when only the engine is in memory.
load_game:
    call find_machine
    IF HAS_PICTURE
        call load_picture
    ENDIF
    ld a, (has_ay)
    or a
    call nz, fill_banks
    ld a, FIRST_LEVEL
    ; fall through

; A = level that must be in memory.
need_level:
    ld hl, level_here
    cp (hl)
    ret z
    ld b, a
    ld a, (hl)                  ; the tape has just passed this one
    ld (hl), b
    ld c, PROMPT_NONE
    cp NO_LEVEL
    jr z, .prompt
    inc c
    cp b
    jr c, .prompt
    inc c
.prompt:
    push bc
    ld l, b
    ld h, 0
    add hl, hl
    add hl, hl
    add hl, hl
    add hl, hl
    ld de, level_table
    add hl, de
    push hl
    pop iy
    pop bc
    ld a, (has_ay)
    or a
    jr nz, .in_banks
    IF HAS_PICTURE
        ld a, c
        or a
        call nz, show_loading   ; the first level loads behind the picture
    ELSE
        call show_loading
    ENDIF
    call .load
    call .next
    call .load
    jr .unpack_tiles
.in_banks:
    IF HAS_PICTURE
        ld a, c
        or a
        call nz, clear_screen
    ELSE
        call clear_screen
    ENDIF
    call copy_from_bank
    call .next
    call copy_from_bank
.unpack_tiles:
    ld de, PAIRS
    call .unpack
    ld de, -LEVEL_ENTRY
    add iy, de
    ld de, MAP
    call .unpack
    ld hl, IM2_TABLE            ; the packed tiles ran a little way into this
    ld de, IM2_TABLE + 1
    ld bc, 256
    ld (hl), IM2_BYTE
    ldir
    IF HAS_PLAYER && CRUMBLE_CELLS
        ld hl, crumble_log
        ld (crumble_log_end), hl
    ENDIF
    IF HAS_PLAYER && PICKUP_CELLS
        ld hl, pickup_log
        ld (pickup_log_end), hl
    ENDIF
    ret
.next:
    ld de, LEVEL_ENTRY
    add iy, de
    ret
.load:
    ld l, (iy + T_PLACE)
    ld h, (iy + T_PLACE + 1)
    push hl
    pop ix
    jp load_block
.unpack:
    ld l, (iy + T_PLACE)
    ld h, (iy + T_PLACE + 1)
    jp unpack

; IY = table entry. The map's place is where banks are paged in, so it goes by way of the tiles'.
COPY_SIZE   EQU 0x2000
copy_from_bank:
    ld l, (iy + T_ADDRESS)
    ld h, (iy + T_ADDRESS + 1)
    ld c, (iy + T_LENGTH)
    ld b, (iy + T_LENGTH + 1)
    ld e, (iy + T_PLACE)
    ld d, (iy + T_PLACE + 1)
    bit 6, d
    jr z, .copy                 ; the tiles go straight there
.part:
    push bc
    ld a, b
    cp COPY_SIZE / 256
    jr c, .last
    ld bc, COPY_SIZE
.last:
    push de
    push bc
    ld de, PAIRS
    call .copy
    pop bc
    pop de
    push hl
    ld hl, PAIRS
    push bc
    ldir
    pop bc
    pop hl
    ex (sp), hl
    or a
    sbc hl, bc
    ld b, h
    ld c, l
    pop hl
    ld a, b
    or c
    jr nz, .part
    ret
.copy:
    push bc
    ld a, (iy + T_BANK)
    call page_in
    pop bc
    ldir
    ld a, ROM_BANK
    jp page_in

; Read every level and tune from tape.
fill_banks:
    ld iy, level_table
    ld b, 0
.level:
    push bc
    IF HAS_PICTURE
        call restore_picture    ; an error message may have been put over it
    ELSE
        ld c, PROMPT_NONE
        call show_loading
    ENDIF
    call .load
    call .load
    pop bc
    inc b
    ld a, b
    cp LEVEL_COUNT
    jr nz, .level
    IF TUNE_COUNT
        ld a, PROMPT_MUSIC
        call show_prompt
        ld iy, tune_table
        ld b, TUNE_COUNT
.tune:
        push bc
        call .page
.try:
        push ix
        call load_bytes
        pop de
        jr c, .got_tune
        push ix
        pop hl
        or a
        sbc hl, de
        jr nz, .no_tune         ; damaged, so do without it
        push de
        pop ix
        ld a, 0x7F
        in a, (254)
        rra
        jr c, .try              ; it was some other block
.no_tune:
        ld (iy + T_BANK), 0
.got_tune:
        ld de, TUNE_ENTRY
        add iy, de
        pop bc
        djnz .tune
    ENDIF
    ld a, ROM_BANK
    jp page_in
.load:
    call .page
    call load_block
    ld de, LEVEL_ENTRY
    add iy, de
    ret
.page:
    ld l, (iy + T_ADDRESS)
    ld h, (iy + T_ADDRESS + 1)
    push hl
    pop ix
    ld a, (iy + T_BANK)
    jp page_in

; IY = table entry, IX = where to. Waits as long as it takes for the right block.
load_block:
    push ix
    call load_bytes
    pop de
    ret c
    push ix
    pop hl
    push de
    pop ix
    or a
    sbc hl, de
    jr z, load_block            ; some other block, or SPACE was pressed
    ld a, PROMPT_ERROR
    call show_prompt
    jr load_block

; Returns carry if the block loaded. If IX has not moved, it was not the right one.
; This goes into the ROM's tape loader just after its start, which would otherwise
; make SPACE stop the game with a BASIC error.
load_bytes:
    ld a, (iy + T_FLAG)
    ld e, (iy + T_LENGTH)
    ld d, (iy + T_LENGTH + 1)
    scf
    inc d
    ex af, af'
    dec d
    ld a, 0x0F
    out (254), a
    call 0x0562
    ld a, 0
    out (254), a
    ret

; B = level, C = prompt
show_loading:
    push bc
    call show_name
    pop bc
    push bc
    ld a, b
    ld hl, loading_number
    ld (hl), ' '
    inc a
    cp 10
    jr c, .one_digit
    ld (hl), '1'
    sub 10
.one_digit:
    add a, '0'
    inc hl
    ld (hl), a
    ld hl, loading_text
    TEXT_AT 12, 8
    ld b, LOADING_LENGTH
    call print
    pop bc
    ld a, c
; A = prompt
show_prompt:
    IF HAS_PICTURE
        push af
        ld hl, ATTRS + PROMPT_ROW * 32 + 4
        ld b, PROMPT_LENGTH
        call clear_colours
        pop af
    ENDIF
    ld hl, prompts - PROMPT_LENGTH
    ld de, PROMPT_LENGTH
    ld b, a
    inc b
.find:
    add hl, de
    djnz .find
    TEXT_AT PROMPT_ROW, 4
    ld b, PROMPT_LENGTH
    jp print

loading_text:   DB "LOADING LEVEL "
loading_number: DB "  "
LOADING_LENGTH EQU $ - loading_text
prompts:
    DB "                        "
    DB "     PLAY THE TAPE      "
    DB "REWIND AND PLAY THE TAPE"
    DB "TAPE ERROR. REWIND A BIT"
    DB "THEN MUSIC (SPACE SKIPS)"
    ASSERT $ - prompts == 5 * PROMPT_LENGTH

level_table:
    LEVEL_TABLE
    ASSERT $ - level_table == LEVEL_COUNT * 2 * LEVEL_ENTRY
tune_table:
    TUNE_TABLE
    ASSERT $ - tune_table == TUNE_COUNT * TUNE_ENTRY
level_here: DB NO_LEVEL
    INCLUDE "zx0.asm"
