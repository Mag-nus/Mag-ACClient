-- Stays in the world and says once a minute that it is still there. For load tests.
-- It hears what is said to the character, and joins any fellowship it is asked into.

on("chat", function(message)
    if message.kind == "tell" then
        print(message.sender .. " tells you: " .. message.text)
    end
end)

on("confirmation", function(question)
    -- true answers yes, anything else answers no.
    return question.kind == "Fellowship"
end)

local minutes = 0

while true do
    sleep(60)
    minutes = minutes + 1
    print(character.name() .. " has been in the world for " .. minutes .. " min, with " .. #world.objects() .. " things nearby")
end
