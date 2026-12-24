; What the tape loads: a short program with the engine packed behind it. It is assembled
; after main.asm, whose code it holds.
    DEVICE ZXSPECTRUM48
    INCLUDE "format.inc"

    ORG BOOT
    di
    ld sp, 0                    ; BASIC's stack is about to be overwritten
    ld hl, packed_low
    ld de, EXTRA_CODE
    call unpack
    ld hl, packed_code
    ld de, IM2_TABLE
    call unpack
    jp LOW_CODE                 ; from_tape, in levels.asm
    INCLUDE "zx0.asm"
packed_low:
    INCBIN "low.zx0"
packed_code:
    INCBIN "code.zx0"
    SAVEBIN "boot.bin", BOOT, $ - BOOT
