-- Goes through the account's characters, one after the other, and writes down what each of them carries.
--
-- What it is for: an example of a script that starts at the character list, and a first check that it works on a server. It is also
-- a quick way to find out which character has something.
--
-- What it does:
--   - it logs in each of the account's characters, in the order the character list shows them;
--   - it writes the character's level and what it carries to files/characters/<name>.txt, in the client's own folder;
--   - it logs the character out and goes on with the next. The characters do nothing else in the world;
--   - a character that can't enter the world is skipped, and the log says why.
-- The session ends after the last one.
--
-- Run it without a character, so that it starts at the character list:
--     Mag-ACClient-cli -h <server> -a <account> --script scripts/testing/list-characters.lua

-- How long the server gets to tell of everything a character carries, in seconds.
local SETTLE = 3

-- Started for one character, a script can't change to another.
if account.character() then
    error("start this script without a character, so that it begins at the character list")
end

local done = 0

for _, who in ipairs(account.characters()) do
    -- One that is being deleted can't be logged in.
    if who.deleted_in then
        print(who.name .. " is waiting to be deleted")
    else
        local ok, why = account.log_in(who)

        if not ok then
            log.warn(who.name .. " can't be logged in: " .. tostring(why))
        else
            sleep(SETTLE)

            local lines = { who.name .. ", level " .. tostring(character.level()) }

            for _, item in ipairs(inventory.items() or {}) do
                table.insert(lines, item.stack > 1 and item.name .. " x" .. item.stack or item.name)
            end

            local file_name = "characters/" .. who.name .. ".txt"
            local written, problem = file.write(file_name, table.concat(lines, "\n") .. "\n")

            if written then
                print(who.name .. ": " .. (#lines - 1) .. " things, in files/" .. file_name)
                done = done + 1
            else
                log.warn(problem)
            end

            account.log_out()
        end
    end
end

print("Wrote down " .. done .. " characters")
