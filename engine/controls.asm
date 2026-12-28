; ---------------------------------------------------------------------------
; The keyboard and joysticks, which all work at once:
;   O P Q A SPACE
;   Kempston            its own port, if there is one: see go_quiet in sound.asm
;   Sinclair, or a +2   the number keys, 1 to 5 in one socket and 6 to 0 in the other

; Returns what is held in E, one bit for each KEY_. Keeps HL.
read_held:
    call read_sticks
    ld b, 0xDF                  ; P, O
    in a, (c)
    cpl
    and 3
    or e
    ld e, a
    ld b, 0x7F                  ; SPACE
    in a, (c)
    rra
    jr c, .no_slash
    set KEY_SLASH, e
.no_slash:
    ld b, 0xFB                  ; Q
    in a, (c)
    rra
    jr c, .no_up
    set KEY_UP, e
.no_up:
    ld b, 0xFD                  ; A
    in a, (c)
    rra
    ret c
    set KEY_DOWN, e
    ret

; The same for joysticks alone. Returns 0xFE in C.
read_sticks:
    ld bc, 0xF7FE               ; 1 to 5: left, right, down, up, fire
    in a, (c)
    cpl
    ld e, a
    ld b, 0xEF                  ; 0 to 6: fire, up, down, right, left
    in a, (c)
    cpl
    ld b, 5
.turn_round:
    rra
    rl d
    djnz .turn_round
    ld a, d
    or e
    and 0x1F
    ld e, a
    and 3
    jp pe, .kempston            ; neither or both
    ld a, e
    xor 3                       ; right comes first in ours
    ld e, a
.kempston:
    ld a, (has_kempston)
    or a
    ret z
    in a, (0x1F)
    and 0x1F
    or e
    ld e, a
    ret

; Returns carry unless SPACE or a joystick's button is pressed. Keeps HL.
read_fire:
    call read_held
    ld a, e
    cp 1 << KEY_SLASH
    ASSERT KEY_SLASH == 4
    ret
has_kempston: DB 0
