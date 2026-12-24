-- Hunts where the character stands: fights the monsters that come near, takes what is worth having from what it kills, heals
-- itself, and keeps its spells up.
--
-- It is a sample to start from. Put your own names in the settings below. It fights in melee and heals with a healing kit.
-- It doesn't rest, sell, or travel: take the character to a place it can hold before you start it.
--
-- Run it with:
--   Mag-ACClient-cli -h <server> -a <account> -P <password> -i 0 --dats <folder> --script scripts/hunting/hunt.lua
--
-- It needs the dat files (--dats): without them the client doesn't know the spells or the most health the character can have, and
-- can't walk.
--
-- docs/Scripting.md lists every function used here.

---------------------------------------------------------------- settings

-- Names are written as the game shows them, in any case. A * stands for anything: "*Olthoi*" is every name with Olthoi in it.

local MONSTERS = { "*" }                -- what to fight
local RANGE = 15                        -- meters: monsters further off than this are left alone
local WEAPON = nil                      -- the weapon to fight with, such as "*Sword*". nil for the one in the hand at the start

local HEAL_BELOW = 0.6                  -- heal when less than this part of the health is left
local HEAL_WITH = "*Healing Kit*"

local SPELLS = {}                       -- spells to keep on the character, such as { "Strength Self I", "Armor Self I" }
local CAST_AGAIN_AT = 120               -- seconds: a spell with less time left than this is cast again
local WAND = "*Wand*"                   -- what to hold while casting

local TAKE = { "Pyreal", "*Trade Note*", "*Mana Stone*", "*Key" }   -- what to take from a corpse, whatever it is worth
local TAKE_WORTH = 2000                 -- take anything worth at least this much too; nil for only the names above

local LOG_OUT_ON_DEATH = true

---------------------------------------------------------------- small helpers

local DRAW_TIME = 2                     -- seconds the character needs to draw a weapon
local REACH = 3                         -- meters: nearer than this it strikes without walking first
local CORPSE_WAIT = 8                   -- seconds after a kill that the corpse has to appear

-- Whether a name fits one of the names in a list.
local function fits(name, list)
    for _, entry in ipairs(list) do
        -- Characters such as . and - mean something in a Lua pattern. A % in front makes each one stand for itself.
        local plain = string.gsub(entry:lower(), "[%^%$%(%)%%%.%[%]%+%-%?]", "%%%0")
        local pattern = string.gsub(plain, "%*", ".*")
        if string.match(name:lower(), "^" .. pattern .. "$") then return true end
    end
    return false
end

-- Logs a problem the first time it comes up, and not every second after that.
local said = {}
local function warn_once(text)
    if not said[text] then
        said[text] = true
        log.warn(text)
    end
end

-- What the character has in its hand, or nil. A slot is where something is worn or held.
local function in_hand()
    for _, item in ipairs(inventory.equipped()) do
        if item.slot == "MeleeWeapon" or item.slot == "TwoHanded" or item.slot == "Held" then return item end
    end
    return nil
end

-- Puts something in the character's hand, by name, if it isn't there yet.
local function hold(name)
    local held = in_hand()
    if held and fits(held.name, { name }) then return true end

    local item = inventory.find(name)
    if not item then
        warn_once("the character has no " .. name)
        return false
    end

    local ok, why = inventory.equip(item)
    if not ok then warn_once("can't hold the " .. item.name .. ": " .. why) end
    return ok
end

-- Goes into a combat mode, and gives the character time to draw.
local function be_in(mode)
    if combat.mode() == mode then return true end

    local ok, why = combat.mode(mode)
    if not ok then
        warn_once(why)
        return false
    end

    sleep(DRAW_TIME)
    return true
end

---------------------------------------------------------------- healing

local function heal()
    local most = character.max_health()
    if not most then
        warn_once("the most health the character can have isn't known: --dats is missing")
        return
    end

    local health = character.health()
    if health == 0 or health >= most * HEAL_BELOW then return end

    local ok, why = use(HEAL_WITH, character.id())
    if ok then
        print("healing, at " .. health .. " of " .. most)
    else
        warn_once("couldn't heal: " .. why)
    end
end

---------------------------------------------------------------- spells

-- Puts the weapon back in the hand. A character that fights with its bare hands only puts the wand away.
local function take_up_weapon()
    if WEAPON then
        hold(WEAPON)
    else
        local held = in_hand()
        if held then inventory.dequip(held) end
    end
end

-- Casts the spells that are about to run out, or that the character doesn't have on it.
local function keep_spells()
    local missing = {}

    for _, spell in ipairs(SPELLS) do
        local left, why = character.time_left(spell)

        if not left then
            warn_once(why)
        elseif left < CAST_AGAIN_AT then
            table.insert(missing, spell)
        end
    end

    if #missing == 0 then return end

    -- A combat mode goes with what is in the hand, so that is changed in peace mode.
    combat.mode("peace")
    if hold(WAND) and be_in("magic") then
        for _, spell in ipairs(missing) do
            -- A spell can fizzle, so each is tried up to three times.
            for try = 1, 3 do
                local ok, why = cast(spell)
                if ok then
                    print("cast " .. spell)
                    break
                end

                log.debug(spell .. ": " .. why)
                if try == 3 then warn_once("couldn't cast " .. spell .. ": " .. why) end
            end
        end
    end

    combat.mode("peace")
    take_up_weapon()
end

---------------------------------------------------------------- fighting

local leave_until = {}                  -- monsters to leave alone, by ID, each until a time by now()

local function pick_monster()
    for _, monster in ipairs(world.objects({ kind = "monster", within = RANGE })) do    -- nearest first
        if fits(monster.name, MONSTERS) and now() >= (leave_until[monster.id] or 0) then return monster end
    end
    return nil
end

local function fight(monster)
    if monster.distance > REACH then
        local ok, why = movement.go_to(monster, { within = 2, timeout = 20 })
        if not ok then
            log.debug("can't get to the " .. monster.name .. ": " .. why)
            leave_until[monster.id] = now() + 30
            return
        end
    end

    if not be_in("melee") then
        sleep(DRAW_TIME)
        return
    end

    -- This waits until the attack is over, which for a character that repeats its attacks is when the monster is dead.
    -- The timer below heals the character meanwhile.
    local struck = combat.attack(monster)

    if combat.health() == 0 then
        leave_until[monster.id] = now() + 60    -- dead. Its body still lies there
    elseif not struck then
        leave_until[monster.id] = now() + 3
    end
end

---------------------------------------------------------------- looting

local kills = {}                        -- kills whose corpse hasn't been looked into: the server's line, and until when to look
local looked_into = {}                  -- corpses already opened, or refused, by ID

on("kill", function(kill)
    print(kill.text)
    table.insert(kills, { text = kill.text, give_up_at = now() + CORPSE_WAIT })
end)

-- The nearest corpse of what a kill was about. The server's line for a kill has the monster's name in it.
local function find_corpse(kill)
    for _, corpse in ipairs(world.objects({ kind = "corpse", within = RANGE })) do
        local whose = string.match(corpse.name, "^Corpse of (.+)$")
        if whose and not looked_into[corpse.id] and string.find(kill.text, whose, 1, true) then return corpse end
    end
    return nil
end

local function is_worth_taking(item)
    return fits(item.name, TAKE) or (TAKE_WORTH ~= nil and item.value >= TAKE_WORTH)
end

local function loot(corpse)
    looked_into[corpse.id] = true

    if corpse.distance > REACH then movement.go_to(corpse, { within = 1.5, timeout = 20 }) end

    local ok, why = container.open(corpse)
    if not ok then
        print("left the " .. corpse.name .. ": " .. why)
        return
    end

    for _, item in ipairs(container.items()) do
        if is_worth_taking(item) then
            ok, why = container.take(item)
            if ok then
                print("took " .. (item.stack > 1 and item.stack .. " " or "") .. item.name)
            else
                print("couldn't take the " .. item.name .. ": " .. why)
            end
        end
    end

    container.close()
end

-- Looks into the corpse of each kill, once it is there.
local function loot_kills()
    while #kills > 0 do
        local corpse = find_corpse(kills[1])

        if corpse then
            table.remove(kills, 1)
            loot(corpse)
        elseif now() > kills[1].give_up_at then
            table.remove(kills, 1)
        else
            sleep(0.5)
        end
    end
end

---------------------------------------------------------------- the hunt

on("death", function(death)
    log.warn("died: " .. death.text)
    if LOG_OUT_ON_DEATH then logout() end
end)

if WEAPON then
    hold(WEAPON)
else
    local held = in_hand()
    if held and held.slot ~= "Held" then WEAPON = held.name end
end

every(1, heal)

while true do
    keep_spells()
    loot_kills()

    local monster = pick_monster()
    if monster then
        fight(monster)
    else
        sleep(1)
    end
end
