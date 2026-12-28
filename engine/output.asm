; ---------------------------------------------------------------------------
; The parts of sound that must keep time, so they need memory the screen never slows.
; sound.asm decides what to play.

; ---------------------------------------------------------------------------
; Part of the interrupt on a 128K. Takes the same time whatever it writes.
output_registers:
    push bc
    push de
    ld hl, (buffer_at)
    ld a, l
    xor 16                      ; the other one next time
    ld (buffer_at), a
    ld c, 0xFD
    ld de, 0xFFC0               ; D selects a register. OUTI takes one off E before writing
    xor a
    DUP 13
        ld b, d
        out (c), a
        ld b, e
        outi
        inc a
    EDUP
    ld a, (hl)
    inc hl
    ld b, d
    out (c), a
    ld b, e
    outi
    pop de
    pop bc
    jp isr_done

buffer_at:  DW buffers
    ALIGN 32
buffers:
    DUP 2
        DB 0, 0, 0, 0, 0, 0, 0, 0x3F, 0, 0, 0, 0, 0, 12, 0, 0
    EDUP

; ---------------------------------------------------------------------------
; Wait for the next frame. On a 48K, make the effect's sound until it comes.
; The loops notice the interrupt within 80 T-states, which drawing has to spare.
; The tone loop takes 67 T-states, or about 69 with the screen's interference. The studio relies on that.

wait_frame:
    ld a, (effect_now)
    and FX_SOUND | FX_NOISE | FX_NO_TONE
    jr z, .quiet
    ld c, a
    ld a, (has_ay)
    or a
    jr nz, .quiet
    ld a, (effect_now)
    and FX_VOLUME
    jr z, .quiet
    ld de, (effect_now + 4)
    ld hl, (beep_phase)
    bit 7, c
    ld b, 16
    ld a, (frames)
    ld c, a
    jr nz, .noise
.tone:
    add hl, de
    ld a, h
    rlca
    sbc a, a
    and b
    out (254), a
    ld a, (frames)
    cp c
    jr z, .tone
.stop:
    ld (beep_phase), hl
    xor a
    out (254), a
    ret
.noise:                         ; the ROM is random enough
    add hl, de
    ld a, h
    and 0x1F
    ld h, a
    ld a, (hl)
    and b
    out (254), a
    ld a, (frames)
    cp c
    jr z, .noise
    jr .stop
.quiet:
    halt
    ret

beep_phase: DW 0

; ---------------------------------------------------------------------------
; The title tune on a beeper: two notes at once, taking turns. Runs with interrupts off
; until between_rows says to stop. Rows of: high note, low note, length in frames + 128 for a drum.
; 0xFF and an address carries on from there.
    IF BEEPER_ROWS && HAS_PLAYER
; Each time round takes 113 T-states, or about 115 with the screen's interference. The studio relies on that.
QUARTER     EQU 152             ; times round in a quarter of a frame

play_beeper_tune:
    ld hl, (beeper_at)
.row:
    ld (beeper_at), hl
    call between_rows
    ret c
    ld a, (hl)
    inc hl
    cp 0xFF
    jr nz, .notes
    ld e, (hl)
    inc hl
    ld d, (hl)
    ex de, hl
    jr .row
.notes:
    call .note
    push de
    ld a, (hl)
    inc hl
    call .note
    ld a, (hl)
    inc hl
    ld (.next_row + 1), hl
    pop hl                      ; high in HL for now, low in DE
    ld c, a
    push de
    ex de, hl
    exx
    pop de
    ld hl, 0
    exx
    ld hl, 0
    ld a, c
    and 0x7F
    add a, a
    add a, a
    ld ixh, a
    bit 7, c
    jr z, .play
    ; A drum: a frame of noise from the ROM
    push hl
    push de
    ld hl, 0
    ld de, 0x0147
    ld c, 8
.beat:
    ld b, 135
.hit:
    add hl, de
    ld a, h
    and 0x1F
    ld h, a
    ld a, (hl)
    and 16
    out (254), a
    djnz .hit
    dec c
    jr nz, .beat
    pop de
    pop hl
    ld a, ixh
    sub 4
    ld ixh, a
    jr z, .next_row
.play:
    ld c, 16
.quarter:
    ld b, QUARTER
.loop:
    add hl, de
    ld a, h
    rlca
    sbc a, a
    and c
    out (254), a
    ld a, (.loop)               ; hold it as long as the other one
    exx
    add hl, de
    ld a, h
    rlca
    sbc a, a
    and 16
    out (254), a
    exx
    djnz .loop
    dec ixh
    jr nz, .quarter
.next_row:
    ld hl, 0
    jp .row

; A = note. Returns its step in DE. Keeps HL.
.note:
    push hl
    ld l, a
    ld h, 0
    add hl, hl
    ld de, note_steps
    add hl, de
    ld e, (hl)
    inc hl
    ld d, (hl)
    pop hl
    ret

; HL = the next row of the beeper tune. Returns carry if it is time to stop.
between_rows:
    call read_fire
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


    ASSERT $ <= 0xC000            ; the interrupt runs with a music bank paged in
