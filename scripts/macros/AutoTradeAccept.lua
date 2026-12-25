-- AutoTradeAccept: accepts a trade once the other player has accepted it, if that player is on the list below.
--
-- It is for moving items between your own characters: one offers and accepts, and the other accepts by itself.
-- It doesn't open trades or offer items. It accepts whatever is in the trade window when the other player accepts.
-- As in Mag-Tools, it acts at most once every two seconds. That keeps the server's word of this character's own acceptance from
-- setting it off again, and leaves it quiet on a character whose player has just accepted by hand.
--
-- Run it with:  Mag-ACClient-cli -h <server> -a <account> -P <password> -i 0 --script scripts/macros/AutoTradeAccept.lua
-- Or from a script of your own in the scripts folder:  require("macros.AutoTradeAccept")
--
-- From Mag-Tools: Macros/AutoTradeAccept.cs. Its list holds regular expressions. This one holds names, with * for any run of
-- characters, as the other script functions take them.

local WHITELIST = {                     -- who to accept trades from. With the list empty, nobody
    -- "Bob the Mule",                  -- one character, by its whole name. Capitals matter
    -- "Mule *",                        -- every character whose name starts with "Mule "
}

local SECONDS_BETWEEN = 2               -- the least time between two acceptances it acts on

-- Turns a name from the list into a Lua pattern that has to match a whole name.
local function to_pattern(name)
    -- Characters such as . and - mean something in a pattern. A % in front makes each one stand for itself.
    local plain = string.gsub(name, "[%^%$%(%)%%%.%[%]%+%-%?]", "%%%0")
    local pattern = string.gsub(plain, "%*", ".*")
    return "^" .. pattern .. "$"
end

local function is_whitelisted(name)
    for _, entry in ipairs(WHITELIST) do
        if string.match(name, to_pattern(entry)) then return true end
    end
    return false
end

local last_acted = nil                  -- now() when it last acted on an acceptance. nil is "not yet"

on("trade", function(event)
    if event.kind ~= "accepted" then return end

    if last_acted and now() - last_acted < SECONDS_BETWEEN then return end
    last_acted = now()

    -- The server also says so when this character accepts.
    if event.player_id == character.id() then return end

    -- The name is missing when the client doesn't know the player's character.
    if not event.player then return end

    if not is_whitelisted(event.player) then
        print(event.player .. " accepted a trade, and isn't on the list")
        return
    end

    -- This character may have accepted first. Then there is nothing left to do.
    local open = trade.current()
    if open and open.accepted then return end

    local ok, why = trade.accept()

    if ok then
        print("Accepted the trade with " .. event.player)
    else
        log.warn("Couldn't accept the trade with " .. event.player .. ": " .. why)
    end
end)
