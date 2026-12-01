-- A generic load test: sets the character up, sends it to the hunting ground, and fights what comes near.
--
-- Run it for many accounts with:
--   Mag-ACClient-cli -h <server> -accounts accounts-test1.txt -clients 10 -script loadtest.lua
--
-- docs/Scripting.md lists every function used here.

---------------------------------------------------------------- settings

-- The least time between two things sent to the server, in seconds.
command_delay(0.1)

local BUFF_EVERY = 2 * 3600 + 50 * 60   -- seconds between /buff
local MOVE_EVERY = 6 * 3600             -- seconds between trips to the hunting ground
local MOVE_COMMAND = "/teletoolthoi"    -- the server command that takes the character there

local ATTACK_RANGE = 5                  -- meters: a creature further off than this is left alone
local ATTACK_TIMEOUT = 20               -- seconds one attack may go on before it is given up
local WAIT_WITH_NOTHING_NEAR = 2        -- seconds to wait when there is nothing to attack
local WAIT_AFTER_A_MISS = 1             -- seconds to wait when an attack couldn't be made
local LEAVE_THE_DEAD = 15               -- seconds to leave a creature alone once it is dead, while its body lies there
local LEAVE_THE_UNREACHED = 3           -- seconds to leave a creature alone after an attack on it began no blow
local LEAVE_THE_STUCK = 30              -- seconds to leave one alone after the server never answered an attack on it
local WAIT_AFTER_DRAWING = 2            -- seconds to wait after going into melee mode, for the character to draw its weapon
local REPORT_EVERY = 600                -- seconds between lines in the log that say how it is going
local LOG_WHAT_IS_HEARD = false         -- true to put everything the character hears in the log, at debug, to see why something fails

-- Character options, set on the server with its /config command.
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
    "ListenToAllegianceChat off",
    "HearGeneralChat off",
    "HearTradeChat off",
    "HearLFGChat off",
    "HearPKDeath off",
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

-- Sends the character to the hunting ground, and waits until it has arrived.
local function go_hunting()
    combat.cancel()
    command(MOVE_COMMAND)

    -- The server answers by putting the character in portal space. Give that 5 seconds to start.
    local waited = 0

    while not character.in_portal_space() and waited < 5 do
        sleep(0.25)
        waited = waited + 0.25
    end

    if waited >= 5 then
        log.warn(MOVE_COMMAND .. ": the server didn't move the character")
        return
    end

    while character.in_portal_space() do
        sleep(0.5)
    end

    local place = character.position()
    print("arrived at " .. (place and (place.coordinates or string.format("cell %08X", place.cell)) or "an unknown place"))
end

---------------------------------------------------------------- fighting

local attacks = 0   -- attacks that began at least one blow
local blows = 0     -- blows begun
local kills = 0     -- creatures whose health the server said was gone when the attack on them ended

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
    if character.in_portal_space() then
        sleep(1)
        return
    end

    local target = pick_target()

    if not target then
        sleep(WAIT_WITH_NOTHING_NEAR)
        return
    end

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

    local hit, last_word, begun = combat.attack(target, { timeout = ATTACK_TIMEOUT })
    local health = combat.health()

    log.debug(string.format("attacked %s at %.1f m: %s, %d blows, health %s", target.name, target.distance, tostring(last_word), begun, tostring(health)))

    if health == 0 then
        -- Dead. Its body stays a while, and still looks like a creature.
        kills = kills + 1
        left_alone[target.id] = now() + LEAVE_THE_DEAD
    elseif last_word == "timed out" then
        -- The server never answered. It waits for the character to walk to the creature, which this client can't do yet.
        left_alone[target.id] = now() + LEAVE_THE_STUCK
    elseif not hit then
        -- No blow was begun: it is out of reach, or dying. Try another, and don't ask again at once.
        left_alone[target.id] = now() + LEAVE_THE_UNREACHED
        sleep(WAIT_AFTER_A_MISS)
    end

    if hit then
        attacks = attacks + 1
        blows = blows + begun
    end
end

---------------------------------------------------------------- the run

if LOG_WHAT_IS_HEARD then
    on("chat", function(message)
        log.debug("heard (" .. message.kind .. (message.error and (" " .. message.error) or "") .. ") " .. message.text)
    end)
end

print("setting up " .. tostring(character.name()))

for _, option in ipairs(OPTIONS) do
    command("/config " .. option)
end

for _, line in ipairs(SETUP) do
    command(line)
end

gear_up()

command("/buff")
go_hunting()

-- every(seconds, function) calls the function again and again, while the loop below waits.
every(BUFF_EVERY, function() command("/buff") end)
every(MOVE_EVERY, go_hunting)

every(REPORT_EVERY, function()
    print(string.format("%.0f min: %d attacks, %d blows, %d kills, %d things nearby", now() / 60, attacks, blows, kills, #world.objects()))
end)

while true do
    fight()
end
