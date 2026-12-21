-- LogOutOnDeath: takes the character out of the world when it dies.
--
-- The server tells a character that it died with one line, such as "Frozen Wight Sorcerer's attack stops you cold!".
-- This macro logs the character out when that line comes, as Mag-Tools does with its "Log out on death" option on.
-- In the CLI the session then ends. In the TUI the character goes back to the character list.
--
-- Run it with:  Mag-ACClient-cli -h <server> -a <account> -P <password> -i 0 --script scripts/macros/LogOutOnDeath.lua
-- Or from a script of your own in the scripts folder:  require("macros.LogOutOnDeath")
--
-- From Mag-Tools: Macros/LogOutOnDeath.cs

on("death", function(death)
    log.warn(character.name() .. " died: " .. death.text .. " Logging out.")
    logout()
end)
