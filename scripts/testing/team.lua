-- Shows what characters can do together, and what a script can remember: tries the "team" and "saved" functions.
--
-- What it is for: a first check that the scripts of one Mag-ACClient-cli reach each other, and an example to copy from. The
-- characters don't move, fight or use anything.
--
-- What each character does:
--   - it counts its runs, in a file that is still there the next time;
--   - it takes the first spot of a list that no other character has. A hunting script would go there;
--   - it tells the others which one it took, and logs what they say;
--   - it answers "where?" from another character with its place on the map;
--   - every half minute it logs how the team is doing.
-- It runs until the session ends or the script is stopped.
--
-- Run it for several accounts at once, since the team is the scripts of one program:
--     Mag-ACClient-cli -h <server> --accounts <file> --script scripts/testing/team.lua

local SPOTS = { "north", "east", "south", "west" }

-- Remembered from one run to the next. The 0 is for the first time, when nothing has been saved yet.
local runs = saved.get("runs", 0) + 1
saved.set("runs", runs)
print("This is run " .. runs .. " for " .. character.name())

-- What the others say. What comes before the script listens isn't lost.
on("team", function(note)
    if note.message == "where?" then
        local place = character.position()
        team.tell(note.from, "I am at " .. (place and place.coordinates or "a place that isn't on the map"))
    else
        print(note.from .. ": " .. tostring(note.message))
    end
end)

-- Only one character can have a claim, even when two ask at the same moment. It is free again when that character's script ends.
local spot
for _, name in ipairs(SPOTS) do
    if team.claim(name) then
        spot = name
        break
    end
end

team.say(spot and "I take the " .. spot .. " spot" or "there is no spot left for me")
print("My spot: " .. (spot or "none"))

-- A number that all of them add to.
print("Characters so far: " .. team.add("characters"))

for _, member in ipairs(team.members()) do
    if not member.me then team.tell(member.name, "where?") end
end

every(30, function()
    for _, member in ipairs(team.members()) do
        print(string.format("%s, level %s, %s of %s health, runs %s", member.name, tostring(member.level), tostring(member.health),
            tostring(member.max_health), member.script))
    end
end)
