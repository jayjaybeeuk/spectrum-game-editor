; ---------------------------------------------------------------------------
; The player: walking, jumping, crouching, climbing and slashing.
;
; The player is 24x24 but collides as a 12-pixel-wide body, 6 pixels in from each
; side. E_Y + 24 is the line just below the feet, so standing on map row r means
; E_Y + 24 = r * 8. Nothing stops a jump at the top of the map, so E_Y can be below 0,
; as a signed byte. tools/player_model.py describes the same rules in Python and
; tools/verify_player.py checks that the two agree.

ON_GROUND   EQU 0
IN_AIR      EQU 1
CLIMBING    EQU 2
SLASHING    EQU 3
RIDING      EQU 4               ; holding a swinging rope

BODY_LEFT   EQU 6
BODY_MIDDLE EQU 12
BODY_RIGHT  EQU 17
HEIGHT      EQU 24

KEY_RIGHT   EQU 0
KEY_LEFT    EQU 1
KEY_SLASH   EQU 2
KEY_UP      EQU 3
KEY_DOWN    EQU 4

; Movement on each step of a jump. Falling joins it part of the way through.
jump_arc:
    DB -6, -6, -5, -5, -4, -4, -3, -3, -2, -2, -1, -1, 0
fall_arc:
    DB 0, 1, 1, 2, 2, 3, 3, 4, 4, 5, 5
arc_end:
    DB 6
FALL        EQU fall_arc - jump_arc
ARC_LAST    EQU arc_end - jump_arc

; ---------------------------------------------------------------------------
; Returns the keys held in E, and those held now but not last time in D.
read_keys:
    ld bc, 0xDFFE               ; P, O
    in a, (c)
    cpl
    and 3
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
    jr c, .no_down
    set KEY_DOWN, e
.no_down:
    bit KEY_UP, e
    jr z, .not_both
    res KEY_DOWN, e             ; up wins if both are held
.not_both:
    ld hl, last_keys
    ld a, (hl)
    ld (hl), e
    cpl
    and e
    ld d, a
    ret

; ---------------------------------------------------------------------------
; Behaviour of the tile at HL = x, A = y in pixels. Lines above and below the map are empty.
; Keeps BC and DE.
cell_flags:
    cp WIN_ROWS * 8
    jr nc, .outside
    rrca
    rrca
    rrca
    and 31
    add a, MAP / 256
    srl h
    rr l
    srl h
    rr l
    srl h
    rr l
    ld h, a
    ld l, (hl)
    ld h, PAIR_FLAGS / 256
    ld a, (hl)
    ret
.outside:
    xor a
    ret

; The same for a point C pixels across the player. Keeps BC and DE.
player_flags:
    ld l, (ix + E_X)
    ld h, (ix + E_X + 1)
    push de
    ld d, 0
    ld e, c
    add hl, de
    pop de
    jr cell_flags

; Is there something to stand on whose top is at line B? Returns NZ if so. Keeps B and DE.
supported:
    ld c, BODY_LEFT
    call .point
    ret nz
    ld c, BODY_MIDDLE
    call .point
    ret nz
    ld c, BODY_RIGHT
.point:
    ld a, b
    call player_flags
    ld l, a
    and IS_SOLID | IS_PLATFORM
    ret nz
    ld a, l
    and IS_LADDER
    ret z
    ld a, b                     ; the top of a ladder holds the player too
    dec a
    call player_flags
    cpl
    and IS_LADDER
    ret

; Is there a ladder or rope at line A within reach? If so, line the player up
; with it, start climbing and return NZ.
grab_ladder:
    ld b, a
    ld c, 8
    call player_flags
    and IS_LADDER | IS_ROPE
    ld c, 8
    jr nz, .found
    ld a, b
    ld c, 15
    call player_flags
    and IS_LADDER | IS_ROPE
    ret z
    ld c, 15
.found:
    ld l, (ix + E_X)
    ld h, (ix + E_X + 1)
    ld b, 0
    add hl, bc
    ld a, l
    and 0xF8
    ld l, a
    ld bc, -8
    add hl, bc
    ld (ix + E_X), l
    ld (ix + E_X + 1), h
    res 0, (ix + E_Y)
    ld a, CLIMBING
    ld (player_mode), a
    or a
    ret

; Walk or drift sideways if O or P is held and nothing solid is in the way.
; Returns Z if neither is held.
move_sideways:
    bit KEY_RIGHT, e
    jr nz, .right
    bit KEY_LEFT, e
    ret z
    ld (ix + E_FACING), 1
    ld l, (ix + E_X)
    ld h, (ix + E_X + 1)
    ld a, h
    or l
    jr z, .done
    dec hl
    dec hl
    ld c, BODY_LEFT
    jr .check
.right:
    ld (ix + E_FACING), 0
    ld l, (ix + E_X)
    ld h, (ix + E_X + 1)
    ld bc, (LV_MAX_PLAYER_X)
    or a
    sbc hl, bc
    add hl, bc
    jr nc, .done
    inc hl
    inc hl
    ld c, BODY_RIGHT
.check:
    push hl
    ld b, 0
    add hl, bc
    ld a, (ix + E_Y)
    add a, 2
    ld b, 4                     ; four points down the leading edge
.point:
    ld c, a
    push hl
    call cell_flags
    pop hl
    and IS_SOLID
    jr nz, .blocked
    ld a, c
    add a, 7
    djnz .point
    pop hl
    ld (ix + E_X), l
    ld (ix + E_X + 1), h
.done:
    or 1
    ret
.blocked:
    pop hl
    or 1
    ret

; ---------------------------------------------------------------------------
update_player:
    ld ix, player
    call read_keys
    ld a, (game_state)
    or a
    jp nz, .not_playing
    ld hl, player_safe
    ld a, (hl)
    or a
    jr z, .steady
    dec (hl)
    ld a, (hl)
    and 2
    rrca
    rrca                        ; blink while nothing can hurt
.steady:
    or 1
    ld (ix + E_KIND), a
    ld a, (player_mode)
    dec a
    jp z, .in_air
    dec a
    jp z, .climb
    dec a
    jp z, .slash
    dec a
    jp z, .ride

; On the ground
    bit KEY_SLASH, d
    jp nz, .start_slash
    bit KEY_UP, e
    jr z, .not_up
    ld a, (ix + E_Y)
    add a, 16
    call grab_ladder
    jp nz, .climb_pose
    bit KEY_UP, d               ; holding the key down does not keep jumping
    jr z, .not_up
    xor a
    jp .leave_ground
.not_up:
    bit KEY_DOWN, e
    jr z, .not_down
    ld a, (ix + E_Y)
    add a, HEIGHT
    call grab_ladder
    jp nz, .climb_pose
    ld hl, player_crouch
    jr .stand
.not_down:
    call move_sideways
    ld hl, player_idle
    jr z, .stand
    ld hl, player_walk
.stand:
    push hl
    ld a, (ix + E_Y)
    add a, HEIGHT
    ld b, a
    call supported
    pop hl
    jp nz, .animate
    ld a, FALL
.leave_ground:
    ld (arc_position), a
    or a
    ld a, SFX_JUMP
    call z, play_sound
    ld a, IN_AIR
    ld (player_mode), a
    ld hl, player_jump
    jp .animate

.in_air:
    call move_sideways
    ld a, (arc_position)
    cp FALL
    jr c, .no_grab              ; catch ladders on the way down only
    bit KEY_UP, e
    jr z, .no_grab
    ld a, (ix + E_Y)
    add a, 16
    call grab_ladder
    jp nz, .climb_pose
    IF ENEMY_COUNT
        call grab_rope
        jp nz, .ride_pose
    ENDIF
.no_grab:
    ld a, (arc_position)
    ld c, a
    ld b, 0
    ld hl, jump_arc
    add hl, bc
    cp ARC_LAST
    jr z, .fastest
    inc a
    ld (arc_position), a
.fastest:
    ld a, (hl)
    or a
    jp p, .falling

    add a, (ix + E_Y)           ; rising
    ld b, a
    ld c, BODY_LEFT
    call player_flags
    and IS_SOLID
    jr nz, .bump
    ld a, b
    ld c, BODY_MIDDLE
    call player_flags
    and IS_SOLID
    jr nz, .bump
    ld a, b
    ld c, BODY_RIGHT
    call player_flags
    and IS_SOLID
    ld a, b
    jr z, .set_height
.bump:
    ld a, b
    or 7
    inc a
    ld b, a
    ld a, FALL
    ld (arc_position), a
    ld a, b
.set_height:
    ld (ix + E_Y), a
    ld hl, player_jump
    jp .animate

.falling:
    ld c, a
    ld a, (ix + E_Y)
    add a, HEIGHT
    ld l, a                     ; feet before
    add a, c
    ld h, a                     ; and after
    and 0xF8
    ld b, a                     ; the last tile edge passed
    sub l
    jp m, .keep_falling         ; by sign: feet can be above line 0
    push hl
    call supported
    pop hl
    jr z, .keep_falling
    ld a, b
    sub HEIGHT
    ld (ix + E_Y), a
    xor a
    ld (player_mode), a
    ld hl, player_idle
    jp .animate
.keep_falling:
    ld a, h
    sub HEIGHT
    ld (ix + E_Y), a
    sub WIN_ROWS * 8 - HEIGHT + 1
    cp 128 - (WIN_ROWS * 8 - HEIGHT + 1)
    jp c, .fell                 ; from there to 127, as more is above the top
    ld hl, player_jump
    ; fall through

.animate:
    call play_animation
    call animate
; What is the player touching?
.touch:
    IF CRUMBLE_CELLS
        ld a, (player_mode)
        or a
        call z, step_on_tiles
    ENDIF
    IF PICKUP_CELLS
        call touch_pickups
    ENDIF
    ld a, (ix + E_Y)
    add a, 20
    ld b, a
    ld c, 8
    call player_flags
    ld d, a
    ld a, b
    ld c, 15
    call player_flags
    or d
    ld d, a
    and IS_EXIT
    jr z, .no_exit
    call level_complete
    jp move_camera
.no_exit:
    ld a, d
    and IS_HAZARD
    jp z, move_camera
    ld a, (player_safe)
    or a
    ld a, HAZARD_DAMAGE
    call z, hurt_player
    jp move_camera
.fell:
    ld (ix + E_Y), WIN_ROWS * 8 - HEIGHT
    jp lose_life

    IF ENEMY_COUNT
.ride:
    bit KEY_UP, d
    ld a, 0
    jp nz, .leave_ground        ; jump off
    bit KEY_DOWN, e
    ld a, FALL
    jp nz, .leave_ground
    bit KEY_RIGHT, e
    jr z, .not_turning_right
    ld (ix + E_FACING), 0
.not_turning_right:
    bit KEY_LEFT, e
    jr z, .not_turning_left
    ld (ix + E_FACING), 1
.not_turning_left:
    ld iy, (rope_slot)
    ld hl, (rope)
    push hl
    pop ix
    call hand_position
    ld ix, player
    ld (ix + E_X), l
    ld (ix + E_X + 1), h
    ld (ix + E_Y), a
.ride_pose:
    ld hl, player_climb
    call play_animation         ; holding still
    jp .touch
    ELSE
.ride:
    ENDIF

.climb:
    ld a, e
    and 1 << KEY_LEFT | 1 << KEY_RIGHT
    jr z, .stay_on
    call move_sideways          ; let go
    ld a, FALL
    jp .leave_ground
.stay_on:
    bit KEY_UP, e
    jr nz, .climb_up
    bit KEY_DOWN, e
    jp z, .touch
    ld a, (ix + E_Y)
    add a, HEIGHT
    ld c, BODY_MIDDLE
    call player_flags
    ld b, a
    and IS_LADDER | IS_ROPE
    jr z, .climbed_off
    inc (ix + E_Y)
    inc (ix + E_Y)
.climb_pose:
    ld hl, player_climb
    jp .animate
.climbed_off:
    ld a, b
    and IS_SOLID | IS_PLATFORM
    ld a, FALL
    jp z, .leave_ground
.step_off:
    xor a
    ld (player_mode), a
    ld hl, player_idle
    jp .animate
.climb_up:
    ld a, (ix + E_Y)
    add a, HEIGHT - 1
    ld c, BODY_MIDDLE
    call player_flags
    and IS_LADDER | IS_ROPE
    jr z, .at_top
    ld a, (ix + E_Y)
    sub 2
    jp m, .touch                ; climbing, unlike jumping, stops at the top
    ld b, a
    ld c, BODY_MIDDLE
    call player_flags
    and IS_SOLID
    jp nz, .touch
    ld (ix + E_Y), b
    jp .climb_pose
.at_top:
    ld a, (ix + E_Y)
    add a, HEIGHT
    ld b, a
    call supported
    jr nz, .step_off
    jp .touch                   ; hang on to the top of a rope

.start_slash:
    ld a, SLASHING
    ld (player_mode), a
    ld hl, player_slash
    call play_animation
    ld a, SFX_SLASH
    call play_sound
    IF HAS_WEAPON
        ; Hold the weapon in front of the player, whichever way they face.
        ld l, (ix + E_X)
        ld h, (ix + E_X + 1)
        ld a, (ix + E_FACING)
        ld (weapon + E_FACING), a
        ld de, WEAPON_DX
        or a
        jr z, .weapon_right
        ld de, WEAPON_DX_LEFT
.weapon_right:
        add hl, de
        ld (weapon + E_X), hl
        ld a, (ix + E_Y)
        add a, WEAPON_DY
        ld (weapon + E_Y), a
        ld ix, weapon
        ld (ix + E_KIND), 1
        call restart_animation
    ENDIF
    ret
.slash:
    IF HAS_WEAPON
        ld ix, weapon
        call animate
        jr nz, .swinging
        ld (ix + E_KIND), 0     ; the swing is over
.swinging:
        ld ix, player
    ENDIF
    call animate
    ret nz
    xor a
    ld (player_mode), a
    IF HAS_WEAPON
        ld (weapon + E_KIND), a
    ENDIF
    ld hl, player_idle
    jp play_animation

.not_playing:
    dec a
    jr nz, .wait_for_space
    ld hl, state_timer          ; dying
    dec (hl)
    ld a, (hl)
    jr z, .died
    and 2
    rrca
    rrca
    or 1
    ld (ix + E_KIND), a
    ret
.died:
    ld a, (lives)
    or a
    ld a, 1
    jr nz, .restart
    ld (ix + E_KIND), 0
    ld a, GAME_OVER
    ld (game_state), a
    ld a, SFX_GAME_OVER
    call play_sound
    xor a
    call start_tune
    ld hl, over_text
    jp end_message
.wait_for_space:
    ld hl, state_timer          ; the message stays a moment even if SPACE is being hammered
    ld a, (hl)
    or a
    jr z, .ready
    dec (hl)
    res KEY_SLASH, d
.ready:
    bit KEY_SLASH, d
    jr nz, .leave
    ld a, (game_state)
    cp COMPLETE
    ret nz
    ld hl, player_idle
    call play_animation
    jp animate
.leave:
    call is_last_level
    ld a, TO_TITLE
    jr z, .restart
    ld a, (game_state)          ; COMPLETE or GAME_OVER
    ASSERT NEXT_LEVEL == COMPLETE && TO_TITLE == GAME_OVER
.restart:
    ld (restart_due), a
    ret

    IF CRUMBLE_CELLS
step_on_tiles:
    ld a, (ix + E_Y)
    add a, HEIGHT
    ld b, a
    ld c, BODY_LEFT
    call .point
    ld c, BODY_MIDDLE
    call .point
    ld c, BODY_RIGHT
.point:
    ld a, b
    call player_flags
    and IS_CRUMBLE
    ret z
    push bc
    call player_cell
    call start_crumbling
    pop bc
    ret
    ENDIF

    IF PICKUP_CELLS
; Six points: either side of the body at three heights.
touch_pickups:
    ld a, (ix + E_Y)
    add a, 4
    call .pair
    ld a, b
    add a, 8
    call .pair
    ld a, b
    add a, 8
.pair:
    ld b, a
    ld c, 8
    call .point
    ld c, 15
.point:
    ld a, b
    call player_flags
    rla                         ; IS_PICKUP
    ret nc
    push bc
    call take_pickup
    pop bc
    ret
    ASSERT IS_PICKUP == 128
    ENDIF

    IF ENEMY_COUNT
; IX = rope, IY = its slot. Returns where the player hangs from it in HL and A.
hand_position:
    ld l, (ix + E_X)
    ld h, (ix + E_X + 1)
    ld a, (iy + S_HAND_X)       ; from -4 to 0
    ld e, a
    rla
    sbc a, a
    ld d, a
    add hl, de
    ld a, (ix + E_Y)
    add a, (iy + S_HAND_Y)
    ret

; Is there a rope's end within 12 pixels across and 8 down? If so, hold it and return NZ.
grab_rope:
    push ix
    ld ix, enemies
    ld iy, slots
    ld b, ENEMY_COUNT
.look:
    push bc
    ld a, (ix + E_KIND)
    or a
    jr z, .no
    ld a, (iy + S_BEHAVIOUR)
    cp DOES_SWING
    jr nz, .no
    call hand_position
    ld c, a
    push hl
    ld de, (player + E_X)
    or a
    sbc hl, de
    ld de, 11
    add hl, de                  ; 0 to 22 if it is close enough
    ld de, 23
    or a
    sbc hl, de
    pop hl
    jr nc, .no
    ld a, (player + E_Y)
    sub c
    add a, 7
    cp 15
    jr nc, .no
    ld (player + E_X), hl
    ld a, c
    ld (player + E_Y), a
    ld (rope), ix
    ld (rope_slot), iy
    ld a, RIDING
    ld (player_mode), a
    pop bc
    pop ix
    or a
    ret
.no:
    call next_slot
    pop bc
    djnz .look
    pop ix
    xor a
    ret

rope:         DW 0
rope_slot:    DW 0
    ENDIF

; ---------------------------------------------------------------------------
move_camera:
    ld hl, (player + E_X)
    ld de, PLAYER_AT
    or a
    sbc hl, de
    jr nc, .not_left
    ld hl, 0
.not_left:
    ld de, (LV_MAX_CAMERA_X)
    or a
    sbc hl, de
    add hl, de
    jr c, .not_right
    ex de, hl
.not_right:
    ld (camera_x), hl
    ret

player_mode:  DB ON_GROUND
arc_position: DB 0
last_keys:    DB 0
