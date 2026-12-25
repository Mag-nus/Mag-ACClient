-- Hunts where the character stands: fights the monsters that come near, takes what is worth having from what it kills, heals
-- itself, and keeps its spells up. It can also go to a vendor to sell what it took and restock, and come back.
--
-- It is a sample to start from. Put your own names in the settings below. It fights with a melee weapon, with a bow or another missile
-- weapon, or with spells. It stays where it stands and lets the monsters come to it, unless CHASE is true. It heals with a healing kit
-- or a spell, and puts its weapon away when there is nothing to fight, because it recovers faster then.
-- Take the character to a place it can hold before you start it.
--
-- Run it with:
--   Mag-ACClient-cli -h <server> -a <account> -P <password> -i 0 --dats <folder> --script scripts/hunting/hunt.lua
--
-- It needs the dat files (--dats): without them the client doesn't know the spells or the most health the character can have, and
-- can't walk.
--
-- A trip to a vendor starts from where the character then stands. It goes on foot, through portals and by recalls, as the settings say.
-- It heals itself on the way and doesn't fight.
--
-- What it takes from a corpse, and what it does with it, is up to the rules in LOOT. It sells and salvages only what this run of the script took
-- to sell or to salvage, and nothing the character had before. What is salvaged is gone, so try your rules with keep first.
--
-- site/scripting/ lists every function used here.

---------------------------------------------------------------- settings

-- Names are written as the game shows them, in any case. A * stands for anything: "*Olthoi*" is every name with Olthoi in it.

local MONSTERS = { "*" }                -- what to fight
local RANGE = 15                        -- meters: monsters further off than this are left alone
local CHASE = false                     -- true: go after monsters that are out of reach. false: stay here, and with a melee weapon fight only
                                        -- what comes within reach. It doesn't answer one that shoots at it from further off
local PEACE_AFTER = 5                   -- seconds without a fight before it goes into peace mode, where health and stamina come back faster.
                                        -- nil to keep the weapon drawn
local WEAPON = nil                      -- the weapon to fight with, such as "*Sword*" or "Yumi". nil for the one in the hand at the start
local AMMUNITION = nil                  -- what a bow shoots, such as "*Arrow", put on when there is none. nil for what is on at the start

-- A spell's name without its level, such as "Flame Bolt", is the best one of the kind that the character can cast at the time.
local ATTACK_SPELLS = {}                -- fight with spells and not with a weapon: { "Flame Bolt", "Frost Bolt" }. It takes the first it can cast
local WEAKEN_WITH = {}                  -- what to cast on a monster before that, such as { "Imperil Other", "Fire Vulnerability Other" }
local HEAL_SPELL = nil                  -- what heals it while it fights with spells, such as "Heal Self". nil for the healing kit
local MANA_SPELL = nil                  -- what to cast when it runs low on mana, such as "Stamina to Mana Self"
local STAMINA_SPELL = nil               -- and when it runs low on stamina, such as "Revitalize Self"
local MANA_BELOW = 0.4                  -- low is less than this part of the mana or the stamina

local HEAL_BELOW = 0.6                  -- heal when less than this part of the health is left
local HEAL_WITH = "*Healing Kit*"

local SPELLS = {}                       -- spells to keep on the character, such as { "Strength Self", "Armor Self I" }
local CAST_AGAIN_AT = 120               -- seconds: a spell with less time left than this is cast again
local WAND = "*Wand*"                   -- what to hold while casting

-- What to do with the things in a corpse: keep, sell or salvage them, or leave them there. The first rule that a thing fits decides, and
-- what fits none is left. A number is the least it has to be. site/scripting/loot.md lists all that a rule can ask for.
local LOOT = {
    { keep = true, name = { "Pyreal", "*Trade Note*", "*Mana Stone*", "*Key" } },
    { sell = true, value = 2000 },
    -- { keep = true, type = "Weapon", max_damage = 60, wield_level = { max = 150 } },
    -- { salvage = true, material = { "Steel", "Iron" }, workmanship = 7 },
}
local SALVAGE_AT = 10                   -- salvage when there are this many things to. It takes an Ust

local VENDOR = nil                      -- who to sell to and buy from, such as "Shopkeeper*". nil for no trips
local WAY_TO_VENDOR = {}                -- places to go by, in order, the last one near the vendor: { "42.1N, 33.6E", "42.4N, 33.9E" }
                                        -- It gets around a house by itself, but not around a lake or a range of hills
                                        -- { portal = "Holtburg*" } goes through a portal, and { recall = "lifestone" } recalls
local WAY_BACK = nil                    -- the way back from there. nil for the same places the other way round, which a way with a portal
                                        -- or a recall in it doesn't allow: then this is needed
local SELL_AT = 20                      -- go when there are this many things to sell
local BUY = {}                          -- what to buy, up to how many: { { name = "Healing Kit", keep = 5 } }
                                        -- Having none left of one of them starts a trip too

local LOG_OUT_ON_DEATH = true
local WAY_FROM_LIFESTONE = nil          -- with LOG_OUT_ON_DEATH = false, the way back to the hunt after a death, written like WAY_TO_VENDOR
                                        -- { } when the lifestone is near enough to walk straight back. nil to stay at the lifestone
                                        -- Back at the hunt it takes its things from its corpse, and puts on again what it wore

---------------------------------------------------------------- small helpers

local DRAW_TIME = 2                     -- seconds the character needs to draw a weapon
local REACH = 3                         -- meters: near enough to a corpse to open it, and to a monster that it doesn't walk up to it first
local STRIKES_WITHIN = 4                -- meters: what the server lets it strike at from where it stands
local CORPSE_WAIT = 8                   -- seconds after a kill that the corpse has to appear
local TRIP_AGAIN = 600                  -- seconds from one trip to the next, so that one that came to nothing isn't made over and over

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

-- What the character wears or holds in one of these slots, or nil.
local function in_slot(...)
    for _, item in ipairs(inventory.equipped()) do
        for _, slot in ipairs({ ... }) do
            if item.slot == slot then return item end
        end
    end
    return nil
end

-- What the character has in its hand, or nil.
local function in_hand()
    return in_slot("MeleeWeapon", "TwoHanded", "MissileWeapon", "Held")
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

local on_a_way = false                  -- it is going somewhere, with its weapon put away

local function heal()
    -- One that fights with spells heals itself with one between them, because it casts one at a time. On a way it takes the kit.
    if HEAL_SPELL and (combat.mode() == "magic" or #ATTACK_SPELLS > 0 and not on_a_way) then return end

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

-- Casts a spell. The server refuses while the character still stands up from picking something up, so it waits for that.
local function cast_when_free(spell, target)
    for try = 1, 6 do
        local ok, why = cast(spell, target)
        if ok or why ~= "YoureTooBusy" then return ok, why end
        sleep(0.5)
    end

    return false, "YoureTooBusy"
end

-- Casts a spell, or the best of its kind when it is named without its level. Returns true and the spell when it came off, or false and why.
local function cast_best(name, target)
    local spell, why = spell_info(name), nil
    if not spell then spell, why = magic.best(name) end

    if not spell then
        warn_once("can't cast " .. name .. ": " .. why)
        return false, why
    end

    local ok, problem = cast_when_free(spell, target)
    if ok then return true, spell end

    log.debug(spell.name .. ": " .. problem)
    return false, problem
end

-- The spell that the character needs for its own health, stamina or mana now, or nil.
local function needed_spell()
    local function is_low(what, most, part) return most ~= nil and what < most * part end
    local tired = is_low(character.stamina(), character.max_stamina(), MANA_BELOW)

    if HEAL_SPELL and is_low(character.health(), character.max_health(), HEAL_BELOW) then
        return HEAL_SPELL
    elseif STAMINA_SPELL and tired then
        return STAMINA_SPELL
    elseif MANA_SPELL and not tired and is_low(character.mana(), character.max_mana(), MANA_BELOW) then
        return MANA_SPELL                       -- it takes a share of the stamina: with little left it costs more than it gives
    end
    return nil
end

-- Sees to the character's own health, stamina and mana, with one spell at most.
local function tend()
    local spell = needed_spell()
    if spell then cast_best(spell) end
end

-- The same between fights, when it may have put its wand away.
local function tend_at_rest()
    if not needed_spell() then return end
    if combat.mode() == "magic" or #ATTACK_SPELLS > 0 and hold(WAND) and be_in("magic") then tend() end
end

-- Puts the weapon back in the hand. A character that fights with its bare hands only puts the wand away.
local function take_up_weapon()
    if #ATTACK_SPELLS > 0 then return end   -- the wand is its weapon
    combat.mode("peace")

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
        local left, why = magic.time_left(spell)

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
                local ok, result = cast_best(spell)
                if ok then
                    print("cast " .. result.name)
                    break
                end

                if try == 3 then warn_once("couldn't cast " .. spell .. ": " .. result) end
            end
        end
    end

    take_up_weapon()
end

---------------------------------------------------------------- fighting

local leave_until = {}                  -- monsters to leave alone, by ID, each until a time by now()

-- How far off the character fights from where it is, or goes to fight.
local function fighting_range()
    if CHASE or #ATTACK_SPELLS > 0 or in_slot("MissileWeapon") then return RANGE end
    return math.min(RANGE, STRIKES_WITHIN)
end

local function pick_monster()
    for _, monster in ipairs(world.objects({ kind = "monster", within = fighting_range() })) do     -- nearest first
        if fits(monster.name, MONSTERS) and now() >= (leave_until[monster.id] or 0) then return monster end
    end
    return nil
end

-- Puts on more ammunition when there is none on. Returns whether the character has something to shoot.
local function load_weapon()
    -- A thrown weapon is its own ammunition, and then there is no name for any.
    if not AMMUNITION or in_slot("MissileAmmo") then return true end

    local item = inventory.find(AMMUNITION)
    if not item then
        warn_once("the character is out of " .. AMMUNITION)
        return false
    end

    local ok, why = inventory.equip(item)
    if not ok then warn_once("can't put on the " .. item.name .. ": " .. why) end
    return ok
end

-- The first spell to attack with that the character can cast now, or nil, for want of mana for one.
local function attack_spell()
    local why
    for _, name in ipairs(ATTACK_SPELLS) do
        local spell, problem = magic.best(name)
        if spell then return spell end
        why = problem
    end

    warn_once("can't attack: " .. why)
    return nil
end

local function fight_with_spells(monster)
    if not hold(WAND) or not be_in("magic") then
        leave_until[monster.id] = now() + 10
        return
    end

    local spell = attack_spell()
    if spell and monster.distance > magic.range(spell) then
        if not CHASE then
            leave_until[monster.id] = now() + 2
            return
        end
        movement.go_to(monster, { within = magic.range(spell) - 2, timeout = 20 })
    end

    -- The monster may resist such a spell, and then it isn't on it.
    for _, name in ipairs(WEAKEN_WITH) do
        for try = 1, 3 do
            if died or not world.get(monster.id) or magic.time_left(name, monster) ~= 0 then break end
            tend()
            cast_best(name, monster)
        end
    end

    -- A bolt may fizzle, be resisted, or hit a wall. When several in a row do no harm, something is wrong.
    local before = nil
    local harmless = 0

    while harmless < 6 and not died and world.get(monster.id) do
        tend()

        spell = attack_spell()
        local ok, why = false, "no spell"
        if spell then ok, why = cast_when_free(spell, monster) end

        if not ok then
            log.debug("no harm done: " .. why)
            sleep(1)                            -- some mana comes back
        end

        local health = combat.health()          -- of the monster cast on. nil until the server says
        if health == 0 then
            leave_until[monster.id] = now() + 60    -- dead. Its body still lies there
            return
        end

        if ok and health and (not before or health < before) then harmless = 0 else harmless = harmless + 1 end
        before = health
    end

    leave_until[monster.id] = now() + 30
end

local function fight(monster)
    if #ATTACK_SPELLS > 0 then return fight_with_spells(monster) end

    local weapon = in_hand()
    local shoots = weapon ~= nil and weapon.slot == "MissileWeapon"

    if shoots and not load_weapon() then
        leave_until[monster.id] = now() + 30
        return
    end

    if CHASE and not shoots and monster.distance > REACH then
        local ok, why = movement.go_to(monster, { within = 2, timeout = 20 })
        if not ok then
            log.debug("can't get to the " .. monster.name .. ": " .. why)
            leave_until[monster.id] = now() + 30
            return
        end
    end

    if not be_in(shoots and "missile" or "melee") then
        sleep(DRAW_TIME)
        return
    end

    -- This waits until the attack is over, which for a character that repeats its attacks is when the monster is dead.
    -- The timer below heals the character meanwhile.
    -- The timeout is how long it may go on with no blow: a few shots are enough to know that a wall is in the way.
    local struck, why, _, misses = combat.attack(monster, { timeout = shoots and 8 or 20, chase = CHASE })

    if combat.health() == 0 then
        leave_until[monster.id] = now() + 60    -- dead. Its body still lies there
    elseif why == "YouAreOutOfAmmunition" then
        return                                  -- more is put on before the next shot
    elseif not struck and misses > 0 then
        leave_until[monster.id] = now() + 60    -- something is in the way of every shot
    elseif not struck then
        leave_until[monster.id] = now() + 3
    end
end

---------------------------------------------------------------- looting

local kills = {}                        -- kills whose corpse hasn't been looked into: the server's line, and until when to look
local looked_into = {}                  -- corpses already opened, or refused, by ID
local to_do = {}                        -- what to do with the things taken, "sell" or "salvage", by ID
local strayed = false                   -- whether it may have left its place for a corpse

loot.rules(LOOT)

on("kill", function(kill)
    print(kill.text)
    table.insert(kills, { text = kill.text, give_up_at = now() + CORPSE_WAIT })
end)

-- The nearest corpse of what a kill was about. The server's line for a kill has the monster's name in it.
local function find_corpse(kill)
    for _, corpse in ipairs(world.objects({ kind = "corpse", within = fighting_range() + 1 })) do
        local whose = string.match(corpse.name, "^Corpse of (.+)$")
        if whose and not looked_into[corpse.id] and string.find(kill.text, whose, 1, true) then return corpse end
    end
    return nil
end

-- What there is to sell, or to salvage. Something taken may since have been used, dropped, or put on a stack.
local function things_to(action)
    local things = {}
    for _, item in ipairs(inventory.items()) do
        if to_do[item.id] == action then table.insert(things, item) end
    end
    return things
end

local function search(corpse)
    looked_into[corpse.id] = true
    strayed = true

    if corpse.distance > REACH then movement.go_to(corpse, { within = 1.5, timeout = 20 }) end

    local ok, why = container.open(corpse)
    if not ok then
        print("left the " .. corpse.name .. ": " .. why)
        return
    end

    for _, item in ipairs(container.items()) do
        local action, why_not = loot.check(item)
        if not action then
            print("left the " .. item.name .. ": " .. why_not)
        elseif action ~= "leave" then
            ok, why = container.take(item)
            if ok then
                print("took " .. (item.stack > 1 and item.stack .. " " or "") .. item.name)
                if action ~= "keep" then to_do[item.id] = action end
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
            search(corpse)
        elseif now() > kills[1].give_up_at then
            table.remove(kills, 1)
        else
            sleep(0.5)
        end
    end
end

-- Breaks down what was taken for it.
local function salvage()
    local things = things_to("salvage")
    local ok, made = inventory.salvage(things)

    if ok then
        for _, bag in ipairs(made) do print("salvaged " .. bag.units .. " units of " .. bag.material) end
    else
        -- Without a salvaging tool, for one. They stay in the packs, and the script doesn't try again.
        log.warn("kept " .. #things .. " things to salvage: " .. made)
        for _, item in ipairs(things) do to_do[item.id] = nil end
    end
end

---------------------------------------------------------------- going places

local camp = character.position()       -- where the hunt began
local died = false                      -- since the character last came back
local revived = false                   -- and it stands at its lifestone again

-- Whether a step of a way takes the character through portal space, from where it can't walk back.
local function is_jump(step)
    return type(step) == "table" and (step.portal ~= nil or step.recall ~= nil)
end

-- Goes one step of a way.
local function go(step)
    if is_jump(step) then
        if step.portal then return travel.portal(step.portal) end
        return travel.recall(step.recall)
    end
    return movement.go_to(step, { within = 3 })
end

-- Goes a way, step by step. Returns how many of its steps it got through.
local function go_steps(way)
    for i, step in ipairs(way) do
        local ok, why

        -- When the character heals itself the server may take it over for a moment, which ends the walk. So it sets off again.
        -- A server also lets some seconds pass between two portals.
        for try = 1, 5 do
            if died then return i - 1 end
            ok, why = go(step)
            if ok then break end
            sleep(2)
        end

        if not ok then
            log.warn("stopped on the way at " .. tostring(character.position().coordinates) .. ": " .. why)
            return i - 1
        end
    end
    return #way
end

local function go_along(way)
    on_a_way = true
    local reached = go_steps(way)
    on_a_way = false
    return reached
end

-- A way with one more step at its end.
local function with_last(way, step)
    local whole = {}
    for _, one in ipairs(way) do table.insert(whole, one) end
    table.insert(whole, step)
    return whole
end

---------------------------------------------------------------- selling and restocking

local next_trip_at = 0                  -- by now()

-- How many of something the character has, in its packs or on it. What doesn't stack has a stack of 0, and is one.
local function count(name)
    local total = 0
    for _, items in ipairs({ inventory.items(), inventory.equipped() }) do
        for _, item in ipairs(items) do
            if fits(item.name, { name }) then total = total + math.max(1, item.stack) end
        end
    end
    return total
end

local function wants_a_trip()
    if not VENDOR or now() < next_trip_at then return false end
    if #things_to("sell") >= SELL_AT then return true end

    for _, want in ipairs(BUY) do
        if count(want.name) == 0 then return true end
    end
    return false
end

local function sell()
    local things = {}
    local worth = 0

    for _, item in ipairs(things_to("sell")) do
        local price, why = vendor.price(item)
        if price then
            table.insert(things, item)
            worth = worth + price
        else
            print("kept the " .. item.name .. ": " .. why)
            to_do[item.id] = nil
        end
    end

    if #things == 0 then return end

    local ok, why = vendor.sell(things)
    if ok then
        print("sold " .. #things .. (#things == 1 and " thing" or " things") .. " for " .. worth)
    else
        log.warn("not everything was sold: " .. why)
    end
    sleep(1)    -- the server tells of the money a moment later
end

local function restock()
    for _, want in ipairs(BUY) do
        local missing = want.keep - count(want.name)
        local shop = vendor.current()
        local wanted = nil

        for _, item in ipairs(vendor.items()) do
            if not wanted and fits(item.name, { want.name }) then wanted = item end
        end

        if missing > 0 and shop and not wanted then
            warn_once("the " .. shop.name .. " doesn't sell " .. want.name)
        elseif missing > 0 and shop then
            -- As many as there is money for. An amount is there when the vendor has only so many.
            local amount = math.min(missing, math.floor(shop.money / wanted.cost), wanted.amount or missing)
            local ok, why = false, "not enough money"

            if amount > 0 then ok, why = vendor.buy(wanted, { amount = amount }) end

            if ok then
                print("bought " .. amount .. " " .. wanted.name)
                sleep(1)
            else
                log.warn("couldn't buy " .. wanted.name .. ": " .. why)
            end
        end
    end
end

local function trade()
    local who = world.find(VENDOR, { kind = "vendor" })
    if not who then
        log.warn("there is no " .. VENDOR .. " here")
        return
    end

    -- As near as the server asks for to use it. Some stand behind a counter, where nobody gets nearer than two meters.
    movement.go_to(who, { within = who.use_radius })

    local ok, why = vendor.open(who)
    if not ok then
        log.warn("the " .. who.name .. " doesn't trade: " .. why)
        return
    end

    sell()
    restock()
    vendor.close()
end

local function make_a_trip()
    local began = character.position()

    print("going to a vendor")
    combat.mode("peace")

    local reached = go_along(WAY_TO_VENDOR)
    if reached == #WAY_TO_VENDOR and not died then trade() end

    local way_back = WAY_BACK
    if not way_back then
        -- Back by the same places, the last one first.
        way_back = {}
        for i = reached, 1, -1 do table.insert(way_back, WAY_TO_VENDOR[i]) end
    end

    way_back = with_last(way_back, began)
    if go_along(way_back) == #way_back then print("back from the vendor") end
    next_trip_at = now() + TRIP_AGAIN
end

---------------------------------------------------------------- after a death

local function come_back_from_death()
    -- The server takes the character to its lifestone some seconds after it died.
    local give_up_at = now() + 60
    while not revived and now() < give_up_at do sleep(0.5) end

    died = false
    kills = {}                          -- those corpses are far away now

    if not WAY_FROM_LIFESTONE then return end

    print("going back to the hunt")
    local way = with_last(WAY_FROM_LIFESTONE, camp)
    if go_along(way) ~= #way then return end
    print("back at the hunt")

    local ok, why, taken = corpse.recover()
    if ok then
        print("took " .. why .. (why == 1 and " thing" or " things") .. " from the corpse")
    else
        log.warn("not everything came back from the corpse: " .. why)
    end

    if not died then movement.go_to(camp) end
end

---------------------------------------------------------------- the hunt

on("death", function(death)
    log.warn("died: " .. death.text)
    if LOG_OUT_ON_DEATH then logout() end
    died, revived = true, false
end)

on("teleport", function() revived = died end)

for _, step in ipairs(WAY_TO_VENDOR) do
    if is_jump(step) and not WAY_BACK then
        error("WAY_TO_VENDOR has a portal or a recall in it, so WAY_BACK has to say how to come back")
    end
end

if WEAPON then
    hold(WEAPON)
else
    local held = in_hand()
    if held and held.slot ~= "Held" then WEAPON = held.name end
end

if not AMMUNITION then
    local worn = in_slot("MissileAmmo")
    if worn then AMMUNITION = worn.name end
end

every(1, heal)
if PEACE_AFTER then combat.peace_when_idle(PEACE_AFTER) end

while true do
    if died then come_back_from_death() end

    keep_spells()
    tend_at_rest()
    loot_kills()

    local monster = pick_monster()
    if monster then
        fight(monster)
    elseif #things_to("salvage") >= SALVAGE_AT then
        salvage()
    elseif wants_a_trip() then
        make_a_trip()
    elseif strayed and not CHASE then
        strayed = false
        movement.go_to(camp, { within = 1 })    -- back to its place from the corpses
    else
        sleep(1)
    end
end
