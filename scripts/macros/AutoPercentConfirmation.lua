-- AutoPercentConfirmation: says yes to a tinker or craft that is sure to succeed.
--
-- Before a character tinkers, the server asks it to confirm, with the chance:
--     "You determine that you have a 100 percent chance to succeed."
-- This macro answers yes when the chance is 100 or more, as Mag-Tools does with its "Auto click Yes" tinkering option on.
-- It answers nothing else. A question it leaves goes where it would without the script: the CLI answers no, and the TUI asks the player.
--
-- Run it with:  Mag-ACClient-cli -h <server> -a <account> -P <password> -i 0 --script scripts/macros/AutoPercentConfirmation.lua
-- Or from a script of your own in the scripts folder:  require("macros.AutoPercentConfirmation")
--
-- From Mag-Tools: Macros/AutoPercentConfirmation.cs

local MINIMUM_YES_PERCENT = 100         -- say yes at this chance or better

on("confirmation", function(question)
    -- The server asks other things the same way, such as whether to join a fellowship. Those aren't this macro's to answer.
    if question.kind ~= "CraftInteraction" then return end

    -- Picks the number out from between the fixed words. In a pattern %d+ is one or more digits, and the brackets hand back what
    -- matched inside them. ^ and $ are the start and the end, so a question with more words after it doesn't match, as in Mag-Tools.
    local percent = string.match(question.text, "^You determine that you have a (%-?%d+) percent chance to succeed%.$")

    if percent and tonumber(percent) >= MINIMUM_YES_PERCENT then
        print("Answering yes: " .. question.text)
        return true
    end

    -- Reaching the end returns nothing, which leaves the question unanswered by this script.
end)
