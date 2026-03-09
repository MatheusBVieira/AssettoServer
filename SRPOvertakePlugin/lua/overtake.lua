-- SRP Overtake Plugin — Client-side CSP Lua Script
-- Uses proven ac.getCarState() API matching the reference overtake.lua
-- Final score sent to server via chat message when run ends

----------------------------------------------------------------------
-- Configuration (from server INI config, with safe defaults)
----------------------------------------------------------------------
local function cfgNum(name, default)
    local v = _G[name] or _G["__config__" .. name]
    return tonumber(v) or default
end

local function cfgStr(name, default)
    return tostring(_G[name] or _G["__config__" .. name] or default)
end

local minSpeedKph           = cfgNum("minSpeedKph", 80)
local tooSlowTimeout        = cfgNum("tooSlowTimeoutSeconds", 3)
local overtakeDist          = cfgNum("overtakeDistMeters", 15)
local closeOvertakeDist     = cfgNum("closeOvertakeDistMeters", 5)
local basePoints            = cfgNum("baseOvertakePoints", 100)
local closeMultiplier       = cfgNum("closeOvertakeMultiplier", 3)
local comboDecayRate        = cfgNum("comboDecayPerSecond", 0.1)
local humanCollisionPenalty = cfgNum("humanCollisionMultiplierPenalty", 0.5)
local uiEnabled             = cfgStr("enableUIByDefault", "true") == "true"

local function parseMessages(cfgName, defaults)
    local raw = _G[cfgName] or _G["__config__" .. cfgName]
    if not raw or raw == "" then return defaults end
    local msgs = {}
    for msg in tostring(raw):gmatch("[^|]+") do
        msgs[#msgs + 1] = msg
    end
    return #msgs > 0 and msgs or defaults
end

local overtakeMessages      = parseMessages("overtakeMessages", {"Overtake!", "Nice!", "Clean!"})
local closeOvertakeMessages = parseMessages("closeOvertakeMessages", {"Close Overtake!", "Near Miss!", "Too Close!"})
local collisionMessages     = parseMessages("collisionMessages", {"Collision!", "Oops!", "Crashed!"})

----------------------------------------------------------------------
-- State
----------------------------------------------------------------------
local runActive = false
local runEndTime = -999
local currentScore = 0
local comboMultiplier = 1.0
local lastOvertakeTime = 0
local dangerouslySlowTimer = 0
local highestScore = 0
local scoreSent = false

local lastMessage = ""
local lastMessageTime = -999
local messageDuration = 2.5

-- Per-car tracking for overtake detection (matches reference exactly)
local carsState = {}

-- Debug
local debugNearCars = 0
local debugTotalCars = 0
local totalOvertakes = 0

----------------------------------------------------------------------
-- Helpers
----------------------------------------------------------------------
local function randomMsg(list)
    return list[math.random(#list)]
end

local function formatNumber(n)
    local s = tostring(math.floor(n))
    if #s <= 3 then return s end
    local result = ""
    for i = 1, #s do
        if i > 1 and (#s - i + 1) % 3 == 0 then
            result = result .. ","
        end
        result = result .. s:sub(i, i)
    end
    return result
end

local function getMyCarId()
    local ok, result = pcall(function() return ac.getCarID(0) end)
    if ok and result then return result end
    return "unknown"
end

----------------------------------------------------------------------
-- Run lifecycle
----------------------------------------------------------------------
local function sendScoreToServer(score, combo)
    if score <= 0 then return end
    local carId = getMyCarId()
    local msg = string.format("$SRP:%d:%.1f:%s", math.floor(score), combo, carId)
    ac.sendChatMessage(msg)
end

local function endRun()
    if not runActive then return end
    runActive = false
    runEndTime = os.clock()

    if currentScore > 0 and not scoreSent then
        sendScoreToServer(currentScore, comboMultiplier)
        scoreSent = true
        if currentScore > highestScore then
            highestScore = currentScore
        end
    end

    lastMessage = "Run Over"
    lastMessageTime = os.clock()

    currentScore = 0
    comboMultiplier = 1.0
    dangerouslySlowTimer = 0
end

local function startRun()
    runActive = true
    scoreSent = false
    currentScore = 0
    comboMultiplier = 1.0
    lastOvertakeTime = os.clock()
    dangerouslySlowTimer = 0
    carsState = {}
    totalOvertakes = 0
    lastMessage = "Go!"
    lastMessageTime = os.clock()
end

----------------------------------------------------------------------
-- Main update loop (uses ac.getCarState / ac.getSimState — proven API)
----------------------------------------------------------------------
function script.update(dt)
    -- Player car uses 1-based indexing with ac.getCarState (matches reference)
    local player = ac.getCarState(1)
    if not player then return end

    -- ac.debug("player", tostring(player))
    -- ac.debug("isAIControlled", tostring(player.isAIControlled))
    -- ac.debug("isUserControlled", tostring(player.isUserControlled))
    -- ac.debug("isRemote", tostring(player.isRemote))

    local mySpeed = player.speedKmh or 0
    local now = os.clock()

    -- Run start/stop based on speed
    if not runActive then
        if mySpeed >= minSpeedKph then
            startRun()
        end
        return
    end

    -- Too slow check
    if mySpeed < minSpeedKph then
        if dangerouslySlowTimer == 0 then
            lastMessage = "Too slow!"
            lastMessageTime = now
        end
        dangerouslySlowTimer = dangerouslySlowTimer + dt
        if dangerouslySlowTimer >= tooSlowTimeout then
            endRun()
            return
        end
        comboMultiplier = 1.0
        return
    else
        dangerouslySlowTimer = 0
    end

    -- Combo decay
    local comboFadingRate = comboDecayRate + 0.4 * math.max(0, math.min(1, (mySpeed - 80) / 120))
    comboMultiplier = math.max(1, comboMultiplier - dt * comboFadingRate)

    -- Grow carsState array as needed (matches reference pattern)
    local sim = ac.getSimState()
    local totalCars = sim.carsCount or 0
    while totalCars > #carsState do
        carsState[#carsState + 1] = {}
    end

    local nearCount = 0

    -- Iterate all cars (1-based, matches reference exactly)
    for i = 1, totalCars do
        local car = ac.getCarState(i)
        local state = carsState[i]

        if car.pos:closerToThan(player.pos, overtakeDist) then
            nearCount = nearCount + 1
            local drivingAlong = math.dot(car.look, player.look) > 0.2

            if not drivingAlong then
                state.drivingAlong = false

                -- Near miss bonus (oncoming traffic passed closely)
                if not state.nearMiss and car.pos:closerToThan(player.pos, 3) then
                    state.nearMiss = true
                    if car.pos:closerToThan(player.pos, 2.5) then
                        comboMultiplier = comboMultiplier + 3
                        lastMessage = "Near Miss! +3x combo"
                        lastMessageTime = now
                    else
                        comboMultiplier = comboMultiplier + 1
                        lastMessage = "Near Miss! +1x combo"
                        lastMessageTime = now
                    end
                end
            end

            -- Collision detection (reference uses car.collidedWith == 0)
            if car.collidedWith == 0 then
                lastMessage = randomMsg(collisionMessages) .. " Run Over!"
                lastMessageTime = now
                if currentScore > highestScore then
                    highestScore = math.floor(currentScore)
                end
                endRun()
                return
            end

            -- Overtake detection (exact same algorithm as reference)
            if not state.overtaken and not state.collided and state.drivingAlong then
                local posDir = (car.pos - player.pos):normalize()
                local posDot = math.dot(posDir, car.look)
                state.maxPosDot = math.max(state.maxPosDot, posDot)

                if posDot < -0.5 and state.maxPosDot > 0.5 then
                    -- Calculate points with distance bonus
                    local isClose = car.pos:closerToThan(player.pos, closeOvertakeDist)
                    local distMult = isClose and closeMultiplier or 1.0
                    local points = math.ceil(basePoints * comboMultiplier * distMult)

                    currentScore = currentScore + points
                    comboMultiplier = comboMultiplier + 1
                    lastOvertakeTime = now
                    totalOvertakes = totalOvertakes + 1

                    local msg = isClose and randomMsg(closeOvertakeMessages) or randomMsg(overtakeMessages)
                    lastMessage = msg .. " +" .. formatNumber(points)
                    lastMessageTime = now

                    state.overtaken = true
                end
            end
        else
            -- Car out of range: reset state (matches reference)
            state.maxPosDot = -1
            state.overtaken = false
            state.collided = false
            state.drivingAlong = true
            state.nearMiss = false
        end
    end

    debugNearCars = nearCount
    debugTotalCars = totalCars
end

----------------------------------------------------------------------
-- UI Rendering
----------------------------------------------------------------------
function script.drawUI()
    if not uiEnabled then return end

    local uiState = ac.getUiState()
    local player = ac.getCarState(1)
    if not player then return end

    local now = os.clock()
    local mySpeed = player.speedKmh or 0

    -- Fade out 3s after run ends when score is 0
    local fadeAlpha = 1.0
    if not runActive and currentScore == 0 then
        local elapsed = now - runEndTime
        if elapsed > 3.0 then return end
        if elapsed > 2.0 then fadeAlpha = 1.0 - (elapsed - 2.0) end
    end

    local boxW = 280
    local boxH = 90
    local boxX = 10
    local boxY = 10

    -- Background
    ui.drawRectFilled(
        vec2(boxX, boxY),
        vec2(boxX + boxW, boxY + boxH),
        rgbm(0.05, 0.05, 0.12, 0.85 * fadeAlpha), 8
    )

    -- Border (red when active, grey when idle)
    local borderColor = runActive
        and rgbm(0.91, 0.27, 0.38, 0.8 * fadeAlpha)
        or rgbm(0.4, 0.4, 0.5, 0.5 * fadeAlpha)
    ui.drawRect(vec2(boxX, boxY), vec2(boxX + boxW, boxY + boxH), borderColor, 8, 2)

    -- Score
    ui.setCursor(vec2(boxX + 15, boxY + 8))
    ui.pushFont(ui.Font.Title)
    ui.textColored(formatNumber(currentScore), rgbm(1, 1, 1, fadeAlpha))
    ui.popFont()

    ui.sameLine(0, 5)
    ui.pushFont(ui.Font.Small)
    ui.textColored("pts", rgbm(0.6, 0.6, 0.6, fadeAlpha))
    ui.popFont()

    -- Highest score
    if highestScore > 0 and not runActive then
        ui.setCursor(vec2(boxX + 15, boxY + 36))
        ui.pushFont(ui.Font.Small)
        ui.textColored("Best: " .. formatNumber(highestScore), rgbm(0.6, 0.6, 0.6, fadeAlpha * 0.7))
        ui.popFont()
    end

    -- Combo multiplier
    local comboColor
    if comboMultiplier >= 5 then
        comboColor = rgbm(1, 0.84, 0, fadeAlpha)
    elseif comboMultiplier >= 3 then
        comboColor = rgbm(1, 0.5, 0, fadeAlpha)
    else
        comboColor = rgbm(0.33, 0.84, 0.41, fadeAlpha)
    end

    ui.setCursor(vec2(boxX + boxW - 80, boxY + 8))
    ui.pushFont(ui.Font.Title)
    ui.textColored(string.format("x%.1f", comboMultiplier), comboColor)
    ui.popFont()

    -- Message with fade-out
    if lastMessage and #lastMessage > 0 then
        local elapsed = now - lastMessageTime
        if elapsed < messageDuration then
            local alpha = fadeAlpha
            if elapsed > messageDuration - 0.5 then
                alpha = alpha * (messageDuration - elapsed) / 0.5
            end
            ui.setCursor(vec2(boxX + 15, boxY + 52))
            ui.pushFont(ui.Font.Main)
            ui.textColored(lastMessage, rgbm(1, 1, 1, alpha))
            ui.popFont()
        end
    end

    -- Speed indicator bar at bottom
    local speedRatio = math.min(mySpeed / minSpeedKph, 1.0)
    local barY = boxY + boxH - 6
    local barW = (boxW - 4) * speedRatio
    local barColor = speedRatio >= 1.0
        and rgbm(0.33, 0.84, 0.41, 0.8 * fadeAlpha)
        or rgbm(0.91, 0.27, 0.38, 0.5 * fadeAlpha)

    ui.drawRectFilled(vec2(boxX + 2, barY), vec2(boxX + 2 + barW, barY + 4), barColor, 2)
end

----------------------------------------------------------------------
-- Toggle button in CSP Extra panel
----------------------------------------------------------------------
function script.extraControl(dt, index, totalWidth)
    if index > 0 then ui.sameLine(0, 4) end
    local label = uiEnabled and "Overtake: ON " or "Overtake: OFF"
    if ui.button(label, vec2(100, 24)) then
        uiEnabled = not uiEnabled
    end
    if ui.isItemHovered() then
        ui.tooltip(string.format(
            "Toggle Overtake HUD\nScore: %s pts | Combo: x%.1f\nBest: %s pts\nNear: %d / Total: %d | Overtakes: %d",
            formatNumber(currentScore), comboMultiplier,
            formatNumber(highestScore), debugNearCars, debugTotalCars, totalOvertakes
        ))
    end
    return 1
end
