; ---------------------------------------------------------------------------
; Sound: choosing effects and reading music. output.asm holds the parts that make it.
; This must sit below 0xC000, because music is read from a memory bank paged in there.
;
; On a 128K, update_sound works out the sound chip's registers for the next two frames
; once each step, in the free time after the game logic. The interrupt then only copies
; them out, which takes the same short time every frame.
;
; On a 48K, wait_frame plays the current effect on the beeper in whatever time is left
; before the next frame. There is no music during play on a 48K, only on the title screen.
;
; Music, one entry a frame:
;   0xxxxxxx               registers that change: bits 0-5 = R0 R2 R4 R8 R9 R10,
;                          bit 6 = another byte follows: R1 R3 R5 R6 R7 R11 R12 R13.
;                          Then the new values in that order.
;   1nnnnnnn, address      play n frames from earlier on, which hold no entries like this
;   0xFF, address          carry on from there
; Effects, one entry a step: flags (0 = end), tone period (2), noise period, beeper step (2)
FX_VOLUME   EQU 15
FX_SOUND    EQU 0x20            ; always set, so that no entry looks like the end
FX_NO_TONE  EQU 0x40
FX_NOISE    EQU 0x80
FX_SIZE     EQU 6

ROM_BANK    EQU 0x10            ; the 48K ROM, with bank 0
AY_WAIT     EQU 26              ; what output_registers takes off the wait for the beam

; A = effect. A more important one in the same step wins. Keeps everything but AF.
play_sound:
    push hl
    ld hl, sound_due
    cp (hl)
    jr c, .less
    ld (hl), a
.less:
    pop hl
    ret

update_sound:
    ld hl, sound_due
    ld a, (hl)
    ld (hl), 0
    ld hl, effect_playing
    or a
    jr z, .no_new
    cp (hl)
    jr c, .no_new               ; something more important is still playing
    ld (hl), a
    add a, a
    ld e, a
    ld d, 0
    ld hl, effect_table - 2
    add hl, de
    ld e, (hl)
    inc hl
    ld d, (hl)
    ld (effect_at), de
.no_new:
    xor a
    ld (effect_now), a
    ld a, (effect_playing)
    or a
    jr z, .no_effect
    ld hl, (effect_at)
    ld a, (hl)
    or a
    jr nz, .step
    ld (effect_playing), a
    jr .no_effect
.step:
    ld de, effect_now
    DUP FX_SIZE
        ldi
    EDUP
    ld (effect_at), hl
.no_effect:
    ld a, (has_ay)
    or a
    ret z
    ld a, (music_bank)
    or a
    call nz, page_in
    ld de, buffers
    ld a, e
    ld (buffer_at), a           ; both frames of this step have been played by now
    call next_frame
    ld de, buffers + 16
    call next_frame
    ld a, ROM_BANK
page_in:
    ld bc, 0x7FFD
    out (c), a
    ret

; Fill the 15 bytes at DE for one frame: R0 to R12, then one more register and its value.
next_frame:
    push de
    ld a, (music_bank)
    or a
    call nz, read_music
    pop de
    push de
    ld hl, registers
    DUP 13
        ldi
    EDUP
    ld a, (hl)                  ; R13 restarts the envelope even if it is the same, so
    ld (hl), 0xFF               ; write it only when asked, or else R12 again
    cp 0xFF
    jr nz, .envelope
    dec hl
    ld a, 12
    ld (de), a
    inc de
    ld a, (hl)
    ld (de), a
    jr .effect
.envelope:
    ld c, a
    ld a, 13
    ld (de), a
    inc de
    ld a, c
    ld (de), a
.effect:
    pop de
    ld hl, effect_now
    ld a, (hl)
    or a
    ret z
    ; An effect takes channel C over.
    ld b, a
    inc hl
    ld a, e
    add a, 4
    ld e, a
    ldi                         ; R4
    ldi                         ; R5
    inc bc                      ; put back what LDI counted
    inc bc
    bit 7, b
    jr z, .keep_noise
    ld a, (hl)
    ld (de), a
.keep_noise:
    inc e
    ld a, (de)
    and 0b11011011
    bit 6, b
    jr z, .tone
    or 0b00000100
.tone:
    bit 7, b
    jr nz, .noise
    or 0b00100000
.noise:
    ld (de), a
    inc e
    inc e
    inc e
    ld a, b
    and FX_VOLUME
    ld (de), a                  ; R10
    ret

read_music:
    ld hl, (music_at)
.entry:
    ld a, (repeat_left)
    or a
    ld a, (hl)
    jr nz, .registers
    cp 0x80
    jr c, .registers
    inc hl
    ld e, (hl)
    inc hl
    ld d, (hl)
    inc hl
    ex de, hl
    inc a
    jr z, .entry                ; 0xFF: start again from there
    and 0x7F
    dec a
    ld (repeat_left), a
    ld (repeat_return), de
    ld a, (hl)
.registers:
    inc hl
    ld c, a
reg = 0
    MACRO CHANGED which
        rr c
        jr nc, .same
        ld a, (hl)
        inc hl
        ld (registers + which), a
.same:
    ENDM
    CHANGED 0
    CHANGED 2
    CHANGED 4
    CHANGED 8
    CHANGED 9
    CHANGED 10
    rr c
    jr nc, .done
    ld c, (hl)
    inc hl
    CHANGED 1
    CHANGED 3
    CHANGED 5
    CHANGED 6
    CHANGED 7
    CHANGED 11
    CHANGED 12
    CHANGED 13
.done:
    ld a, (repeat_left)
    or a
    jr z, .not_repeating
    dec a
    ld (repeat_left), a
    jr nz, .not_repeating
    ld hl, (repeat_return)
.not_repeating:
    ld (music_at), hl
    ret

; A = tune, or 0 for silence.
start_tune:
    ld hl, 0
    IF TUNE_COUNT
        or a
        jr z, .found
        ld l, a
        add hl, hl
        ld d, h
        ld e, l
        add hl, hl
        add hl, de              ; six bytes each
        ld de, tune_table - TUNE_ENTRY + T_BANK
        add hl, de
        ld a, (hl)              ; 0 if it did not load
        inc hl
        ld e, (hl)
        inc hl
        ld d, (hl)
        ex de, hl
.found:
    ENDIF
    ld (music_bank), a
    ld (music_at), hl
    xor a
    ld (repeat_left), a
    ld hl, silence
    ld de, registers
    ld bc, 14
    ldir
    ret

; Stop the music and any effect, and wait until that has been heard. That is also a good time to
; look for a Kempston joystick. Without one its port has whatever the screen chip is reading, which
; just after an interrupt is nothing: every bit is set, as if left and right were pressed together.
go_quiet:
    di
    xor a
    ld (sound_due), a
    ld (effect_playing), a
    call start_tune
    call update_sound           ; let the chip fall silent
    ei
    halt
    halt
    di
    IF HAS_PLAYER
        in a, (0x1F)
        and 3
        sub 3
        ld (has_kempston), a
    ENDIF
    ret

silence:        DB 0, 0, 0, 0, 0, 0, 0, 0x3F, 0, 0, 0, 0, 0, 0xFF
registers:      DB 0, 0, 0, 0, 0, 0, 0, 0x3F, 0, 0, 0, 0, 0, 0xFF
music_at:       DW 0
music_bank:     DB 0
repeat_left:    DB 0
repeat_return:  DW 0
has_ay:         DB 0
sound_due:      DB 0
effect_playing: DB 0
effect_at:      DW 0
effect_now:     DS FX_SIZE
