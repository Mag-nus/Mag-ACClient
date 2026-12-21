-- A load-test script: keeps a character in the world, and logs once a minute that it is still there.
--
-- What it is for: holding many sessions open against a server, to see whether they stay connected and how the server carries
-- them. The character doesn't move, fight or use anything.
--
-- What it does:
--   - once a minute it logs the character's name, how long it has been in the world, and how many things the client knows of
--     around it;
--   - it logs each tell the character gets;
--   - it says yes to every invitation into a fellowship, and no to every other question the server asks.
-- It runs until the session ends or the script is stopped.
--
-- Run it for every account in a file with:
--     Mag-ACClient-cli -h <server> --accounts <file> --script scripts/testing/stay-in-world.lua

on("chat", function(message)
    if message.kind == "tell" then
        print(message.sender .. " tells you: " .. message.text)
    end
end)

on("confirmation", function(question)
    -- true answers yes and false answers no. This is one or the other for every question.
    return question.kind == "Fellowship"
end)

local minutes = 0

while true do
    sleep(60)
    minutes = minutes + 1
    print(character.name() .. " has been in the world for " .. minutes .. " min, with " .. #world.objects() .. " things nearby")
end
