-- AutoRecharge: refills the mana of what the character wears, when the server says an item is running low.
--
-- The server warns with a line such as "Your Gold Olthoi Koujia Sleeves is low on Mana."
-- From then on, ten times a second, this macro takes one step:
--   1. If the character carries an infinite mana stone, one that is never used up, it uses that on the character, which fills
--      everything worn. While it carries one it uses nothing else, so nothing is spent.
--   2. Otherwise it does what Mag-Tools' mana recharger does. It uses a Mana Stone that has mana in it.
--      To know what a stone holds it examines each one first, one a step.
--   3. If no stone has mana, it uses a Mana Charge.
-- It stops when the server says "The Mana Stone gives ...", which is what a stone or charge that worked makes it say.
--
-- Run it with:  Mag-ACClient-cli -h <server> -a <account> -P <password> -i 0 --script scripts/macros/AutoRecharge.lua
-- Or from a script of your own in the scripts folder:  require("macros.AutoRecharge")
-- A script has one handler for chat. One that needs chat for itself keeps what require gives back, and passes each message on:
--     local recharger = require("macros.AutoRecharge")
--     on("chat", function(message) ... recharger.heard(message) end)
--
-- From Mag-Tools: Macros/AutoRecharge.cs and Macros/ManaRecharger.cs. Three things differ:
--   - Mag-Tools doesn't know infinite stones from others. Step 1 is this macro's own.
--   - Mag-Tools never gives up. This does after GIVE_UP_AFTER seconds, so that a character nobody watches doesn't ask forever.
--   - Mag-Tools picks the charge with the least mana among those its player has examined. This uses the first one it finds.

local INFINITE_STONES = { 30254 }       -- the weenie class IDs (wcid) of the mana stones that are never used up, which are used
                                        -- before any other. 30254 is ACE's manastonerareeternalmajor. Add your server's own
local THINK_EVERY = 0.1                 -- seconds between steps
local WAIT_BEFORE_ANOTHER = 5           -- seconds one stone or charge gets to work before a different one is tried
local GIVE_UP_AFTER = 60                -- seconds until it stops trying, or nil to keep trying as Mag-Tools does

local stop_thinking = nil               -- while it is recharging, the function that stops the steps. nil when it isn't
local started_at = 0                    -- now() when this recharge began
local mana_in = {}                      -- the mana each stone held when examined in this recharge, by the stone's ID
local last_used_id = nil                -- the stone or charge it last used
local last_used_at = nil                -- now() when it did

-- The same IDs as a table to look one up in: is_infinite[30254] is true, and is_infinite of any other number is nil.
local is_infinite = {}
for _, wcid in ipairs(INFINITE_STONES) do is_infinite[wcid] = true end

-- Whether an item is a mana stone or charge with these words in its name. The true makes find look for the words as they are.
local function is_mana_item(item, words)
    return item.type == "ManaStone" and string.find(item.name, words, 1, true) ~= nil
end

local function stop()
    if stop_thinking then
        stop_thinking()
        stop_thinking = nil
    end
end

-- Uses a stone or charge on the character.
-- A different one than last time has to wait: the last one may still be about to work and end the recharge.
local function apply(item)
    if last_used_id ~= item.id and last_used_at and now() - last_used_at < WAIT_BEFORE_ANOTHER then return end

    last_used_id = item.id
    last_used_at = now()

    local ok, why = use(item, character.id())
    if not ok then log.debug("Using the " .. item.name .. ": " .. tostring(why)) end
end

-- One step. It returns as soon as it has done one thing, and the next step looks at everything afresh.
local function think()
    if GIVE_UP_AFTER and now() - started_at > GIVE_UP_AFTER then
        log.warn("Gave up recharging after " .. GIVE_UP_AFTER .. " s: nothing in the pack filled the items")
        stop()
        return
    end

    local items = inventory.items()

    -- An infinite stone. It always has mana, so it isn't examined first.
    for _, item in ipairs(items) do
        if is_infinite[item.wcid] then
            apply(item)
            return
        end
    end

    -- A stone that had mana in it when examined.
    for _, item in ipairs(items) do
        if is_mana_item(item, "Mana Stone") and (mana_in[item.id] or 0) > 0 then
            apply(item)
            return
        end
    end

    -- None did. Examine a stone that hasn't been examined in this recharge.
    for _, item in ipairs(items) do
        if is_mana_item(item, "Mana Stone") and mana_in[item.id] == nil then
            local told = appraise(item)

            -- With no answer from the server it stays unexamined, and is asked about again.
            if told then mana_in[item.id] = told.properties.ItemCurMana or 0 end
            return
        end
    end

    -- No stone has mana. Use a charge.
    for _, item in ipairs(items) do
        if is_mana_item(item, "Mana Charge") then
            apply(item)
            return
        end
    end
end

local function start()
    if stop_thinking then return end    -- it is recharging already

    started_at = now()
    mana_in = {}
    stop_thinking = every(THINK_EVERY, think)
end

-- What the macro does with a line of chat.
local function heard(message)
    -- Only the server's own lines count. A player can say the same words.
    if message.kind ~= "servertext" then return end

    if string.find(message.text, "Your", 1, true) and string.find(message.text, " is low on Mana.", 1, true) then
        if not stop_thinking then print("Recharging: " .. message.text) end
        start()
    elseif stop_thinking and string.find(message.text, "The Mana Stone gives", 1, true) then
        print("Recharged: " .. message.text)
        stop()
    end
end

on("chat", heard)

-- What require gives the script that loaded this file.
return { heard = heard }
