; ---------------------------------------------------------------------------
; The high score table. It lasts until the computer is switched off or another game is loaded.
; tools/verify_scores.py checks it against the same rules in Python.

    IF HAS_PLAYER
TABLE_SIZE  EQU 8
INITIALS    EQU 3
SCORE_AT    EQU 5               ; where the score is in an entry, after the initials and a gap
SCORE_LENGTH EQU 7
ENTRY       EQU SCORE_AT + SCORE_LENGTH
FIRST_ROW   EQU 5               ; on the screen, and then every other row
NOTHING_HELD EQU 0
ANY_HELD    EQU 0xFF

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

; Called after a game, with interrupts off. If its score is higher than one in the table, it goes in and
; the player types initials. An equal score goes below the one that was there first.
enter_score:
    xor a
    ld (page_waits), a          ; interrupts are off, so nothing here may wait for one
    ld hl, score + 2
    ld de, new_entry + SCORE_AT
    ld b, 3
.digits:
    ld a, (hl)
    rrca
    rrca
    rrca
    rrca
    call .digit
    ld a, (hl)
    call .digit
    dec hl
    djnz .digits
    ld hl, high_scores + (TABLE_SIZE - 1) * ENTRY + SCORE_AT
    ld c, TABLE_SIZE
.compare:
    push hl
    ld de, new_entry + SCORE_AT
    ld b, SCORE_LENGTH
.same:
    ld a, (de)
    cp (hl)
    jr nz, .different
    inc hl
    inc de
    djnz .same
    scf
.different:
    pop hl
    jr c, .found                ; not higher than this one
    ld de, -ENTRY
    add hl, de
    dec c
    jr nz, .compare
.found:
    ld a, c
    ld (new_place), a
    cp TABLE_SIZE
    ret z
    ld de, ENTRY - SCORE_AT
    add hl, de                  ; its place
    push hl
    ex de, hl
    ld hl, high_scores + (TABLE_SIZE - 1) * ENTRY
    or a
    sbc hl, de
    ld b, h
    ld c, l
    ld hl, high_scores + (TABLE_SIZE - 1) * ENTRY - 1
    ld de, high_scores + TABLE_SIZE * ENTRY - 1
    call nz, .move_down
    pop de
    push de
    ld hl, new_entry
    ld bc, ENTRY
    ldir
    ld hl, entry_page
    call draw_page
    ei
    pop hl                      ; where the next initial goes
    ld bc, ANY_HELD             ; B = initials so far, C = key held. Keys from the game must be let go first
.typing:
    halt
    push hl
    push bc
    call 0x028E                 ; the ROM's KEY_SCAN: Z unless there are two keys
    jr nz, .two_keys
    call 0x031E                 ; and K_TEST: carry and A = character, if there is a key
    pop bc
    pop hl
    jr c, .pressed
    ld c, NOTHING_HELD
    jr .typing
.two_keys:                      ; the next one has been pressed before the last was let go
    pop bc
    pop hl
    jr .typing
.pressed:
    cp c
    jr z, .typing
    ld d, a
    ld a, c
    cp ANY_HELD
    jr z, .typing
    ld a, d
    ld c, a
    cp 13                       ; ENTER
    jr z, .done
    cp '0'                      ; DELETE is on this key
    jr z, .delete
    cp 'A'
    jr c, .typing
    ld a, b
    cp INITIALS
    jr z, .typing
    ld (hl), d
    inc hl
    inc b
    jr .show
.delete:
    ld a, b
    or a
    jr z, .typing
    dec b
    dec hl
    ld (hl), '-'
.show:
    push hl
    push bc
    ld a, (new_place)
    add a, a
    add a, FIRST_ROW
    ld c, a
    call draw_line
    pop bc
    pop hl
    jr .typing
.done:
    ld b, 150                   ; three seconds to admire it
.admire:
    halt
    call read_space
    jr nc, .enough
    djnz .admire
.enough:
    di
    ret
.move_down:
    lddr
    ret
.digit:
    and 15
    add a, '0'
    ld (de), a
    inc de
    ret

    IF BEEPER_ROWS
; HL = the next row of the beeper tune. Returns carry if it is time to stop.
between_rows:
        call read_space
        ccf
        ret c
        ld a, (hl)
        inc a
        ret z                   ; not a row
        inc hl
        inc hl
        ld a, (hl)
        dec hl
        dec hl
        and 0x7F
        rrca                    ; frames to steps. They are even, except perhaps the last
        and 0x3F
        ld b, a
        ld a, (page_left)
        sub b
        ld (page_left), a
        ret
beeper_at:  DW 0
    ENDIF
    ENDIF
