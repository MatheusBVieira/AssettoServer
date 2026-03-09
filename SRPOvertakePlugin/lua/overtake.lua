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
local crashTime = -999
local crashIsPlayer = false
local currentSpeedMult = 1.0

local lastMessage = ""
local lastMessageTime = -999
local messageDuration = 2.5

-- Per-car tracking for overtake detection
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

local function getSpeedMultiplier(speedKph)
    local ratio = math.max(0, (speedKph - 80) / 270) -- 0 a 80km/h, 1 a 350km/h
    return 1.0 + 4.0 * math.sqrt(ratio)              -- 1x a 80, ~5x a 350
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
-- Main update loop
----------------------------------------------------------------------
function script.update(dt)
    local player = ac.getCarState(1)
    if not player then return end

    local mySpeed = player.speedKmh or 0
    local now = os.clock()

    currentSpeedMult = getSpeedMultiplier(mySpeed)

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
    local speedRatio = math.max(0, math.min(1, (mySpeed - 80) / 170))
    local comboFadingRate = comboDecayRate + 0.4 * (1.0 - speedRatio)
    comboMultiplier = math.max(1, comboMultiplier - dt * comboFadingRate)

    -- Zera combo se ficar 3s sem ultrapassar ninguém
    if comboMultiplier > 1.0 and (now - lastOvertakeTime) >= 3.0 then
        comboMultiplier = 1.0
        lastMessage = "Combo lost!"
        lastMessageTime = now
    end

    -- Grow carsState array as needed
    local sim = ac.getSimState()
    local totalCars = sim.carsCount or 0
    while totalCars > #carsState do
        carsState[#carsState + 1] = {}
    end

    local nearCount = 0

    for i = 1, totalCars do
        local car = ac.getCarState(i)
        local state = carsState[i]

        if car.pos:closerToThan(player.pos, overtakeDist) then
            nearCount = nearCount + 1
            local drivingAlong = math.dot(car.look, player.look) > 0.2

            if not drivingAlong then
                state.drivingAlong = false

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

            -- Collision detection
            if car.collidedWith == 0 then
                if car.isRemote then
                    local penalty = math.floor(currentScore * 0.2)
                    currentScore = currentScore - penalty
                    if currentScore < 0 then currentScore = 0 end
                    comboMultiplier = 1.0
                    crashTime = now
                    crashIsPlayer = true
                    lastMessage = randomMsg(collisionMessages) .. " -" .. formatNumber(penalty) .. " pts"
                    lastMessageTime = now
                else
                    -- Colisão com IA: encerra a run
                    crashTime = now
                    crashIsPlayer = false
                    lastMessage = randomMsg(collisionMessages) .. " Run Over!"
                    lastMessageTime = now
                    if currentScore > highestScore then
                        highestScore = math.floor(currentScore)
                    end
                    endRun()
                    return
                end
            end

            -- Overtake detection
            if not state.overtaken and not state.collided and state.drivingAlong then
                local posDir = (car.pos - player.pos):normalize()
                local posDot = math.dot(posDir, car.look)
                state.maxPosDot = math.max(state.maxPosDot, posDot)

                if posDot < -0.5 and state.maxPosDot > 0.5 then
                    local isClose = car.pos:closerToThan(player.pos, closeOvertakeDist)
                    local distMult = isClose and closeMultiplier or 1.0
                    local points = math.ceil(basePoints * comboMultiplier * distMult * currentSpeedMult)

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

    local player = ac.getCarState(1)
    if not player then return end

    local now = os.clock()
    local mySpeed = player.speedKmh or 0

    -- Fade out 3s after run ends
    local fadeAlpha = 1.0
    if not runActive and currentScore == 0 then
        local elapsed = now - runEndTime
        if elapsed > 3.0 then return end
        if elapsed > 2.0 then fadeAlpha = 1.0 - (elapsed - 2.0) end
    end

    ------------------------------------------------------------
    -- Layout constants
    ------------------------------------------------------------
    local X         = 14
    local Y         = 14
    local cellH     = 54
    local gap       = 4
    local scoreH    = 42
    local radius    = 6
    local bgAlpha   = 0.18

    local w3        = 72
    local wMult     = 96
    local totalW    = w3 * 3 + wMult + gap * 3  -- 312

    ------------------------------------------------------------
    -- Cores base
    ------------------------------------------------------------
    local white     = rgbm(1, 1, 1, fadeAlpha)
    local dimWhite  = rgbm(1, 1, 1, 0.45 * fadeAlpha)
    local darkBg    = rgbm(0.06, 0.06, 0.10, bgAlpha * fadeAlpha)
    local accentBg  = rgbm(0.10, 0.10, 0.18, bgAlpha * 1.4 * fadeAlpha)

    local comboColor
    if comboMultiplier >= 8 then
        comboColor = rgbm(1, 0.84, 0, fadeAlpha)
    elseif comboMultiplier >= 5 then
        comboColor = rgbm(1, 0.55, 0.1, fadeAlpha)
    elseif comboMultiplier >= 3 then
        comboColor = rgbm(0.4, 0.9, 1.0, fadeAlpha)
    else
        comboColor = rgbm(0.7, 0.7, 0.75, fadeAlpha)
    end

    local speedRatio = math.min(mySpeed / minSpeedKph, 1.0)
    local speedColor
    if speedRatio >= 1.0 then
        local boost = math.min((mySpeed - minSpeedKph) / 120, 1.0)
        speedColor = rgbm(0.2 + 0.8 * boost, 1.0 - 0.5 * boost, 0.3, fadeAlpha)
    else
        speedColor = rgbm(0.95, 0.3, 0.3, fadeAlpha)
    end

    local totalMult = comboMultiplier * currentSpeedMult
    local multColor
    if totalMult >= 10 then
        multColor = rgbm(1, 0.84, 0, fadeAlpha)
    elseif totalMult >= 5 then
        multColor = rgbm(1, 0.55, 0.1, fadeAlpha)
    else
        multColor = rgbm(0.4, 0.9, 1.0, fadeAlpha)
    end

    ------------------------------------------------------------
    -- Helper: desenha uma célula com label em cima e valor centralizado
    ------------------------------------------------------------
    local function drawCell(cx, cy, cw, ch, label, value, valColor, bg)
        ui.drawRectFilled(vec2(cx, cy), vec2(cx + cw, cy + ch), bg or darkBg, radius)
        ui.setCursor(vec2(cx + 6, cy + 5))
        ui.pushFont(ui.Font.Small)
        ui.textColored(label, dimWhite)
        ui.popFont()
        ui.setCursor(vec2(cx + 6, cy + 18))
        ui.pushFont(ui.Font.Title)
        ui.textColored(value, valColor or white)
        ui.popFont()
    end

    ------------------------------------------------------------
    -- Linha 1: SPEED | PROXIMITY | COMBO | MULT
    ------------------------------------------------------------
    local xSpeed = X
    local xProx  = X + w3 + gap
    local xCombo = X + w3 * 2 + gap * 2
    local xMult  = X + w3 * 3 + gap * 3

    -- SPEED: mostra velocidade em km/h
    drawCell(xSpeed, Y, w3, cellH,
        "SPEED",
        string.format("x%.1f", currentSpeedMult),
        speedColor)

    -- PROXIMITY: mostra multiplicador de velocidade (ex: "x2.3")
    drawCell(xProx, Y, w3, cellH,
        "PROXIMITY",
        "1x",
        rgbm(0.7, 0.7, 0.75, fadeAlpha))

    -- COMBO
    drawCell(xCombo, Y, w3, cellH,
        "COMBO",
        string.format("x%.1f", comboMultiplier),
        comboColor)

    -- MULT (destaque maior)
    drawCell(xMult, Y, wMult, cellH,
        "MULTIPLIER",
        string.format("x%.2f", totalMult),
        multColor,
        accentBg)

    ui.drawRect(
        vec2(xMult, Y),
        vec2(xMult + wMult, Y + cellH),
        rgbm(multColor.r, multColor.g, multColor.b, 0.35 * fadeAlpha),
        radius, 1.5
    )

    ------------------------------------------------------------
    -- Linha 2: SCORE (ocupa toda a largura)
    ------------------------------------------------------------
    local scoreY = Y + cellH + gap

    local isCrash = (now - crashTime) < 1.8

    local scoreBg, scoreTextColor
    if isCrash then
        local flashPhase = math.sin((now - crashTime) * 12)
        local flashIntensity = math.max(0, 1.0 - (now - crashTime) / 1.8)
        scoreBg        = rgbm(0.85 + 0.15 * flashPhase, 0.05, 0.05, (0.92 + 0.08 * flashPhase) * fadeAlpha)
        scoreTextColor = rgbm(1, 1, 1, fadeAlpha)
    else
        scoreBg        = rgbm(0.97, 0.97, 0.97, 0.92 * fadeAlpha)
        scoreTextColor = rgbm(0.08, 0.08, 0.12, fadeAlpha)
    end

    ui.drawRectFilled(
        vec2(X, scoreY),
        vec2(X + totalW, scoreY + scoreH),
        scoreBg, radius
    )

    if isCrash then
        ui.setCursor(vec2(X + 10, scoreY + 6))
        ui.pushFont(ui.Font.Title)
        ui.textColored("CRASH", rgbm(1, 1, 1, fadeAlpha))
        ui.popFont()

        if crashIsPlayer then
            ui.setCursor(vec2(X + 90, scoreY + 12))
            ui.pushFont(ui.Font.Main)
            ui.textColored("-20% pts", rgbm(1, 0.9, 0.9, fadeAlpha * 0.85))
            ui.popFont()
        end
    else
        ui.setCursor(vec2(X + 12, scoreY + 4))
        ui.pushFont(ui.Font.Title)
        ui.textColored(formatNumber(currentScore), scoreTextColor)
        ui.popFont()

        ui.setCursor(vec2(X + totalW - 36, scoreY + scoreH - 18))
        ui.pushFont(ui.Font.Small)
        ui.textColored("pts", rgbm(0.4, 0.4, 0.45, fadeAlpha))
        ui.popFont()

        if highestScore > 0 and not runActive then
            ui.setCursor(vec2(X + 12, scoreY + scoreH - 16))
            ui.pushFont(ui.Font.Small)
            ui.textColored("best " .. formatNumber(highestScore), rgbm(0.45, 0.45, 0.5, fadeAlpha * 0.7))
            ui.popFont()
        end
    end

    ------------------------------------------------------------
    -- Mensagem flutuante
    ------------------------------------------------------------
    if lastMessage and #lastMessage > 0 and not isCrash then
        local elapsed = now - lastMessageTime
        if elapsed < messageDuration then
            local alpha = fadeAlpha
            if elapsed > messageDuration - 0.5 then
                alpha = alpha * (messageDuration - elapsed) / 0.5
            end
            local msgY = Y - 28 + math.sin(elapsed * 3) * 2
            ui.setCursor(vec2(X + 4, msgY))
            ui.pushFont(ui.Font.Main)
            ui.textColored(lastMessage, rgbm(1, 1, 1, alpha))
            ui.popFont()
        end
    end

    ------------------------------------------------------------
    -- Barra de velocidade na base do score box
    ------------------------------------------------------------
    local barY = scoreY + scoreH - 4
    local barW = (totalW - 4) * speedRatio
    local barColor = speedRatio >= 1.0
        and rgbm(0.33, 0.9, 0.45, 0.7 * fadeAlpha)
        or  rgbm(0.95, 0.3, 0.3, 0.5 * fadeAlpha)
    ui.drawRectFilled(vec2(X + 2, barY), vec2(X + 2 + barW, barY + 4), barColor, 2)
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