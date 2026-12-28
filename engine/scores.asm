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
LETTERS     EQU 27              ; A to Z and -
REPEAT      EQU 8               ; frames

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
    ld bc, ANY_HELD             ; B = initials so far, C = what is held. All that is held from the game must be let go first
.typing:
    halt
    push hl
    push bc
    call 0x028E                 ; the ROM's KEY_SCAN: Z unless there are two keys
    jr nz, .two_keys
    call 0x031E                 ; and K_TEST: carry and A = character, if there is a key, and B = any shift
    jr nc, .stick
    cp 'A'
    jr nc, .held
    cp 13                       ; ENTER
    jr z, .held
    cp '0'
    jr nz, .stick
    bit 7, b
    jr z, .held                 ; DELETE. Without the shift it is a Sinclair joystick's button
.stick:
    call read_sticks
    ld a, e                     ; less than any of those characters. 0 if nothing is held
.held:
    pop bc
    pop hl
    cp c
    jr z, .typing
    inc c
    jr nz, .changed
    dec c
    or a
    jr nz, .typing
.changed:
    ld c, a
    or a
    jr z, .typing
    cp 13
    jr z, .done
    cp '0'
    jr z, .delete
    cp 'A'
    jr nc, .letter
    bit KEY_SLASH, a
    jr nz, .fire
    bit KEY_LEFT, a
    jr nz, .delete
    ld d, 1
    bit KEY_UP, a
    jr nz, .turn
    bit KEY_DOWN, a
    jr z, .typing
    ld d, LETTERS - 1
.turn:                          ; to the next of - A B ... Z, or the one before
    ld a, b
    cp INITIALS
    jr z, .typing
    ld a, (hl)
    sub 'A' - 1
    jr nc, .is_letter
    xor a
.is_letter:
    add a, d
    cp LETTERS
    jr c, .in_range
    sub LETTERS
.in_range:
    jr nz, .not_blank
    ld a, '-' - ('A' - 1)
.not_blank:
    add a, 'A' - 1
    ld (hl), a
    call .show
    ld d, REPEAT
.wait:
    halt
    dec d
    jr nz, .wait
    ld c, NOTHING_HELD          ; so that it turns again if it is still held
    jr .typing
.two_keys:                      ; the next one has been pressed before the last was let go
    pop bc
    pop hl
    jr .typing
.fire:                          ; the next initial, or the end after a blank or the last
    halt
    ld a, 0xFE
    in a, (254)
    rra
    jp nc, .typing              ; no, it is the first moment of DELETE, which is CAPS SHIFT and 0
    ld a, b
    cp INITIALS
    jr z, .done
    ld a, (hl)
    cp '-'
    jr z, .done
    inc hl
    inc b
    ld a, b
    cp INITIALS
    jp nz, .typing
.done:
    call read_fire              ; it may be what ended this
    jr nc, .done
    ld b, 150                   ; three seconds to admire it
.admire:
    halt
    push bc
    call read_fire
    pop bc
    jr nc, .enough
    djnz .admire
.enough:
    di
    ret
.letter:
    ld d, a
    ld a, b
    cp INITIALS
    jp z, .typing
    ld (hl), d
    inc hl
    inc b
    jr .show_it
.delete:
    ld c, ANY_HELD              ; if CAPS SHIFT is let go first, the 0 is not a joystick's button
    ld a, b
    or a
    jp z, .typing
    cp INITIALS
    jr z, .after_last
    ld (hl), '-'                ; a joystick may have changed it
.after_last:
    dec b
    dec hl
    ld (hl), '-'
.show_it:
    call .show
    jp .typing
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
    ENDIF
