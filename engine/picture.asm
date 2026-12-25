; ---------------------------------------------------------------------------
; The title picture, which fills the screen. It is the first block on the tape after the
; engine, and stays on the screen while the first level loads. After that a 128K has it in
; a memory bank. A 48K has it only if there was room after the sound (PICTURE_KEPT).
;
; Everything here runs with interrupts off.

    IF HAS_PICTURE
; Called once, before any level is loaded.
load_picture:
    call show_name
    ld iy, picture_entry
    ld a, (has_ay)
    or a
    jr nz, .to_bank
    call need_level.load        ; the tiles are not there yet
    ld hl, PAIRS
    jr unpack_picture
.to_bank:
    call fill_banks.page
    call load_block
picture_from_bank:
    ld a, (picture_entry + T_BANK)
    call page_in
    ld hl, (picture_entry + T_ADDRESS)
    call unpack_picture
    ld a, ROM_BANK
    call page_in
    or a
    ret

; Make sure the picture is on the screen. Returns carry if this machine no longer has it.
restore_picture:
    ld a, (picture_there)
    or a
    jr z, .again
    IF !PICTURE_KEPT
        ld hl, PICTURE_START    ; a snapshot of a 48K has something else in these two bytes
        ld (SCREEN), hl
    ENDIF
    ret
.again:
    ld a, (has_ay)
    or a
    jr nz, picture_from_bank
    IF PICTURE_KEPT
        ld hl, kept_picture
    ELSE
        scf
        ret
    ENDIF
; HL = packed picture. Blacks the screen out first, so that its pixels do not show in the wrong colours.
unpack_picture:
    push hl
    ld hl, ATTRS
    ld de, ATTRS + 1
    ld bc, 767
    ld (hl), l
    ldir
    pop hl
    ld de, SCREEN
    call unpack
    ld a, 1
    ld (picture_there), a
    or a
    ret

; Get B cells ready for text over the picture, from HL in the colours. They must not cross a third of the screen.
clear_colours:
    xor a
    ld (picture_there), a
.cell:
    ld (hl), HUD_ATTR
    inc l
    djnz .cell
    ret

picture_there: DB 0             ; 1 = on the screen, with nothing over it
picture_entry:
    PICTURE_TABLE
    ASSERT $ - picture_entry == LEVEL_ENTRY
    ENDIF
