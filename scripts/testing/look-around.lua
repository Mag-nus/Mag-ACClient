-- A smoke test: shows that a character can enter the world, see what is there and ask the server about it, then logs out.
--
-- What it is for: a first check of a server, an account or a new build. A run takes a few seconds.
--
-- What it logs:
--   - the character's name and level, where it is, and its health, stamina and mana;
--   - how many things it carries and how many it wears;
--   - how many things are around it, and the five nearest with their kind and distance;
--   - the health of the nearest creature that isn't a player, which it asks the server for by examining the creature.
-- Then it takes the character out of the world, which ends the session.
--
-- Run it with:  Mag-ACClient-cli -h <server> -a <account> -P <password> -i 0 --script scripts/testing/look-around.lua

local place = character.position()
print(character.name() .. ", level " .. tostring(character.level()))
print("At " .. (place and (place.coordinates or "an indoor cell") or "nowhere yet"))
print("Health " .. tostring(character.health()) .. ", stamina " .. tostring(character.stamina()) .. ", mana " .. tostring(character.mana()))

-- What it carries. #list is how many things a list has.
local carried = inventory.items()
print("Carrying " .. #carried .. " things, wearing " .. #inventory.equipped())

-- The five nearest things. ipairs goes through a list in order.
local nearby = world.objects()
print(#nearby .. " things nearby")

for i, thing in ipairs(nearby) do
    if i > 5 then break end
    print(string.format("  %-9s %-30s %6.1f m", thing.kind, thing.name, thing.distance or 0))
end

-- Ask the server about the nearest creature that isn't a player.
local creature = world.nearest("monster") or world.nearest("npc")

if creature then
    local told, why = appraise(creature)

    if told then
        print(creature.name .. ": health " .. tostring(told.health) .. " of " .. tostring(told.max_health))
    else
        print("Couldn't examine " .. creature.name .. ": " .. why)
    end
end

logout()
