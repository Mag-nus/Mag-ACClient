-- A generic load test: sets the character up, sends it to the hunting ground, and fights what comes near.
--
-- Run it for many accounts with:
--   Mag-ACClient-cli -h <server> --accounts accounts-test1.txt --clients 10 --script scripts/loadtest.lua
--
-- It loads macros/AutoRecharge.lua, which keeps what the character wears filled with mana. So the macros folder has to be beside
-- this file.
--
-- docs/Scripting.md lists every function used here.

---------------------------------------------------------------- settings

-- The least time between two things sent to the server, in seconds.
command_delay(0.1)

local BUFF_EVERY = 2 * 3600 + 50 * 60   -- seconds between /buff, which is also done at the start
local MANA_CHARGE = 30254               -- the weenie class ID (wcid) of the infinite mana stone that AutoRecharge uses on the
                                        -- character: ACE's manastonerareeternalmajor. A character without one is given it at the
                                        -- start with /ci, which needs the privilege on the server. nil to give none.
                                        -- AutoRecharge.lua has its own list of these, INFINITE_STONES, which must have this one
local WAIT_FOR_NEW_ITEM = 10            -- seconds to wait for an item the server was asked to make
local MOVE_EVERY = 6 * 3600             -- seconds between trips to the hunting ground
local MOVE_COMMAND = "/teletoolthoi"    -- the server command that takes the character there
local WAIT_FOR_PORTAL = 5               -- seconds to wait for the server to start moving the character

-- Within 4 m the server strikes without the character having to walk. Further off it has the character run to the creature, which
-- takes the dat files (--dats) and hasn't been tried against a server yet. So only what is already close is attacked, and when
-- nothing has been for a while the character is sent to the hunting ground again, where it lands somewhere new.
-- The distance is the client's, center to center, from where the server last said the creature was. A creature fighting the
-- character can stand 2 m or more off by it, and one near the limit may be further for the server: that attack times out.
local ATTACK_RANGE = 4                  -- meters: a creature further off than this is left alone. ACE's StickyDistance
local MOVE_WHEN_IDLE_FOR = 600          -- seconds with nothing to attack before going to the hunting ground again; 0 for never.
                                        -- Creatures can take a while to spawn, depending on the place
local ATTACK_TIMEOUT = 20               -- seconds an attack may go on with no blow struck before it is given up
local WAIT_WITH_NOTHING_NEAR = 2        -- seconds to wait when there is nothing to attack
local WAIT_AFTER_A_MISS = 1             -- seconds to wait when an attack couldn't be made
local LEAVE_THE_DEAD = 15               -- seconds to leave a creature alone once it is dead, while its body lies there
local LEAVE_THE_UNREACHED = 3           -- seconds to leave a creature alone after an attack on it struck no blow
local LEAVE_THE_STUCK = 30              -- seconds to leave one alone after the server never answered an attack on it
local WAIT_AFTER_DRAWING = 2            -- seconds to wait after going into melee mode, for the character to draw its weapon
local WAIT_FOR_OPTIONS = 5              -- seconds to wait for the server to apply the options, before saying which it didn't
local REPORT_EVERY = 600                -- seconds between lines in the log that say how it is going
local LOG_WHAT_IS_HEARD = false         -- true to put everything the character hears in the log, at debug, to see why something fails

-- Character options, set on the server with its /config command. The names are the ones /config takes: "/config list" shows them.
local OPTIONS = {
    "VividTargetingIndicator off",
    "ShowTooltips off",
    "CoordinatesOnRadar off",
    "SpellDuration off",
    "DisableMostWeatherEffects on",
    "DisableDistanceFog on",
    "ConfirmVolatileRareUse off",
    "IgnoreAllegianceRequests on",
    "IgnoreFellowshipRequests off",
    "FellowshipShareLoot on",
    "AutoAcceptFellowRequest on",
    "AcceptLootPermits on",
    "AllowGive off",
    "IgnoreTradeRequests on",
    "HearAllegianceChat off",
    "HearGeneralChat off",
    "HearTradeChat off",
    "HearLFGChat off",
    "HearPKDeaths off",
}

-- Other server commands to run once, after the options.
local SETUP = {
    "/cloak player",
    "/neversaydie on",
    "/attackable on",
}

-- The weapons an auto-created character may have been given. The first one found goes in the hand.
local WEAPONS = { "*Mace*", "*Tetsubo*", "*Yari*", "*Pike*" }

---------------------------------------------------------------- helpers

-- Sends a line as if it were typed, and says so in the log if the client wouldn't send it.
local function command(line)
    local ok, why = chat.send(line)

    if not ok then
        log.warn(line .. ": " .. tostring(why))
    end
end

-- Whether the character has a weapon in its hand.
local function has_weapon()
    for _, item in ipairs(inventory.equipped()) do
        if item.slot:find("Weapon") or item.slot:find("TwoHanded") then
            return true
        end
    end

    return false
end

-- Takes off the starter boots, puts on the good ones, and wields a weapon if none is in the hand.
-- Each step may fail because the character doesn't have the thing, and that is fine.
local function gear_up()
    local ok, why = inventory.dequip("*Boots*")
    log.debug("dequip *Boots*: " .. tostring(ok) .. " " .. tostring(why or ""))

    ok, why = inventory.equip("Relic*")
    log.debug("equip Relic*: " .. tostring(ok) .. " " .. tostring(why or ""))

    if has_weapon() then
        return
    end

    for _, weapon in ipairs(WEAPONS) do
        ok, why = inventory.equip(weapon)
        log.debug("equip " .. weapon .. ": " .. tostring(ok) .. " " .. tostring(why or ""))

        if ok then
            return
        end
    end

    log.warn("no weapon to wield: looked for " .. table.concat(WEAPONS, ", "))
end

-- The mana charge in the character's packs, or nil.
local function find_mana_charge()
    for _, item in ipairs(inventory.items()) do
        if item.wcid == MANA_CHARGE then
            return item
        end
    end

    return nil
end

-- Makes sure the character has the mana charge: one that doesn't is given it by the server.
-- Like the retail client, this one says it has entered the world only once everything the character carries has arrived. So a
-- charge that isn't found here isn't there, and a slow login doesn't get the character a second one.
local function ensure_mana_charge()
    if not MANA_CHARGE or find_mana_charge() then
        return
    end

    local line = string.format("/ci %d", MANA_CHARGE)

    print("no mana charge in the pack: " .. line)
    command(line)

    local waited = 0

    while not find_mana_charge() and waited < WAIT_FOR_NEW_ITEM do
        sleep(0.5)
        waited = waited + 0.5
    end

    if not find_mana_charge() then
        log.warn(line .. ": no mana charge came. The character may lack the privilege, or its pack may be full")
    end
end

-- Buffs the character.
local function buff()
    command("/buff")
end

local travelling = false   -- true while the character is on its way, so that two trips aren't started at once
local idle_since = nil     -- when, by now(), the character last had nothing to attack; nil while it has

-- Sends the character to the hunting ground, and waits until it has arrived.
local function go_hunting()
    if travelling then
        return
    end

    travelling = true
    idle_since = nil

    combat.cancel()
    command(MOVE_COMMAND)

    -- The server answers by putting the character in portal space. Give that a while to start.
    local waited = 0

    while not character.in_portal_space() and waited < WAIT_FOR_PORTAL do
        sleep(0.25)
        waited = waited + 0.25
    end

    if waited >= WAIT_FOR_PORTAL then
        log.warn(MOVE_COMMAND .. ": the server didn't move the character")
        travelling = false
        return
    end

    while character.in_portal_space() do
        sleep(0.5)
    end

    travelling = false

    local place = character.position()
    local where = place and (place.coordinates or string.format("cell %08X", place.cell)) or "an unknown place"
    print("arrived at " .. where .. ", with " .. #world.objects({ kind = "monster", within = 40 }) .. " creatures within 40 m")
end

-- Whether an option is on now, by its name in any case, or nil if the client doesn't know the name.
local function option_is_on(name)
    for known, on in pairs(character.options()) do
        if known:lower() == name:lower() then
            return on
        end
    end

    return nil
end

-- Says in the log which of the options didn't take.
-- The server sends the character's options again after each /config, so this waits a while for the last ones to come.
local function check_options()
    local problems = {}
    local waited = 0

    while true do
        problems = {}

        for _, option in ipairs(OPTIONS) do
            local name, setting = option:match("^(%S+)%s+(%S+)$")
            local on = option_is_on(name or option)

            if on == nil then
                table.insert(problems, "'" .. option .. "': " .. tostring(name or option) .. " isn't an option's name")
            elseif on ~= (setting == "on") then
                table.insert(problems, "'" .. option .. "' didn't take: " .. name .. " is " .. (on and "on" or "off"))
            end
        end

        if #problems == 0 or waited >= WAIT_FOR_OPTIONS then
            break
        end

        sleep(0.5)
        waited = waited + 0.5
    end

    for _, problem in ipairs(problems) do
        log.warn("/config " .. problem)
    end
end

---------------------------------------------------------------- fighting

local attacks = 0   -- attacks that struck at least one blow
local blows = 0     -- blows the server reported on, landed or evaded

-- Creatures to leave alone for now, each with the time, by now(), when it may be attacked again.
local left_alone = {}

-- The nearest creature that is close enough and isn't being left alone, or nil.
local function pick_target()
    local time = now()

    for _, creature in ipairs(world.objects({ kind = "monster", within = ATTACK_RANGE })) do
        local until_time = left_alone[creature.id]

        if not until_time or time >= until_time then
            left_alone[creature.id] = nil
            return creature
        end
    end

    return nil
end

-- One round: attacks the nearest creature that is close enough, and waits until that attack is over.
-- The server keeps a character attacking until its target is dead or out of reach, so one attack is usually one creature.
local function fight()
    -- Nothing can be done in portal space.
    if travelling or character.in_portal_space() then
        sleep(1)
        return
    end

    local target = pick_target()

    if not target then
        idle_since = idle_since or now()

        -- Nothing has come near for a while: go where there is something.
        if MOVE_WHEN_IDLE_FOR > 0 and now() - idle_since >= MOVE_WHEN_IDLE_FOR then
            print(string.format("nothing within %d m for %d s, moving on", ATTACK_RANGE, MOVE_WHEN_IDLE_FOR))
            go_hunting()
            return
        end

        sleep(WAIT_WITH_NOTHING_NEAR)
        return
    end

    idle_since = nil

    if combat.mode() ~= "melee" then
        local ok, why = combat.mode("melee")

        if not ok then
            log.warn("can't go into melee mode: " .. tostring(why))
            sleep(WAIT_AFTER_A_MISS)
            return
        end

        -- The retail client attacks only once its character stands ready, and the server refuses an attack made sooner.
        sleep(WAIT_AFTER_DRAWING)
    end

    local started = now()
    local hit, last_word, struck = combat.attack(target, { timeout = ATTACK_TIMEOUT })
    local health = combat.health()

    log.debug(string.format("attacked %s at %.1f m for %.0f s: %s, %d blows, health %s",
        target.name, target.distance, now() - started, tostring(last_word), struck, health and string.format("%.2f", health) or "unknown"))

    if health == 0 then
        -- Dead. Its body stays a while, and still looks like a creature.
        left_alone[target.id] = now() + LEAVE_THE_DEAD
    elseif last_word == "timed out" then
        -- No blow for a while and no word from the server: it is waiting for the character to reach the creature, or the creature
        -- has moved off.
        left_alone[target.id] = now() + LEAVE_THE_STUCK
    elseif not hit then
        -- No blow was struck: it is out of reach, or dying. Try another, and don't ask again at once.
        left_alone[target.id] = now() + LEAVE_THE_UNREACHED
        sleep(WAIT_AFTER_A_MISS)
    end

    if hit then
        attacks = attacks + 1
        blows = blows + struck
    end
end

---------------------------------------------------------------- the run

-- Fills what the character wears with mana whenever the server says an item is running low. The file has its own settings.
-- It starts listening as it is loaded, and uses the mana charge that ensure_mana_charge sees to below.
local recharger = require("macros.AutoRecharge")

if LOG_WHAT_IS_HEARD then
    -- A script has one handler for chat, and this one takes the recharger's place. So it passes on what it hears.
    on("chat", function(message)
        log.debug("heard (" .. message.kind .. (message.error and (" " .. message.error) or "") .. ") " .. message.text)
        recharger.heard(message)
    end)
end

print("setting up " .. tostring(character.name()))

for _, option in ipairs(OPTIONS) do
    command("/config " .. option)
end

check_options()

for _, line in ipairs(SETUP) do
    command(line)
end

ensure_mana_charge()
gear_up()

buff()
go_hunting()

-- every(seconds, function) calls the function again and again, while the loop below waits.
every(BUFF_EVERY, buff)
every(MOVE_EVERY, go_hunting)

every(REPORT_EVERY, function()
    -- combat.kills() is the server's own count, which includes what a sweeping weapon kills beside its target.
    print(string.format("%.0f min: %d attacks, %d blows, %d kills, %d things nearby", now() / 60, attacks, blows, combat.kills(), #world.objects()))

    -- Forget the creatures whose time to be left alone is up. Most are long gone.
    local time = now()

    for id, until_time in pairs(left_alone) do
        if time >= until_time then
            left_alone[id] = nil
        end
    end
end)

while true do
    fight()
end
