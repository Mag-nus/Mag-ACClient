-- Says who the character is and what is around it, then leaves the world.
-- Run it with:  Mag-ACClient-cli -h <server> -a <account> -P <password> -i 0 -script scripts/look.lua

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
