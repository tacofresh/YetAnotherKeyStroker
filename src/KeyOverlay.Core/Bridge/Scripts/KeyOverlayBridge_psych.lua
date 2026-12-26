--[[
  KeyOverlay · Puente de combo para Psych Engine
  ------------------------------------------------
  Escribe el combo, el máximo, los fallos, la puntuación y la precisión de la
  partida en un archivo JSON que lee de fondo YetAnotherKeyStroker.

  Instalación:
    1. Guarda este archivo como  mods/TU-MOD/scripts/KeyOverlayBridge.lua
       (o en la carpeta de scripts de la canción).
    2. Activa «HUD de combo» en la app y deja esta ventana abierta.
    3. La ruta del archivo se rellena sola al exportar el script; si mueves el
       archivo a mano, edita BRIDGE_PATH con la ruta correcta.
]]

local BRIDGE_PATH = [[__KEYOVERLAY_BRIDGE_PATH__]]

local ENGINE = 'psych'
local seq = 0
local sessionId = ''
local lastWrite = 0
local maxCombo = 0

local function jsonEscape(text)
    text = tostring(text or '')
    text = text:gsub('\\', '\\\\'):gsub('"', '\\"'):gsub('\n', '\\n'):gsub('\r', '\\r'):gsub('\t', '\\t')
    return text
end

local function number(value, decimals)
    value = tonumber(value)
    if value == nil then return '0' end
    return string.format('%.' .. tostring(decimals or 0) .. 'f', value)
end

-- Psych refresca estas variables antes de cada call de Lua; se leen de forma
-- defensiva por si el motor es una versión antigua o un fork.
local function intVar(name, fallback)
    local ok, value = pcall(function() return _G[name] end)
    if not ok or value == nil then return fallback or 0 end
    value = tonumber(value)
    if value == nil then return fallback or 0 end
    return math.floor(value)
end

local function songName()
    local ok, value = pcall(function() return songName end)
    if ok and value ~= nil then return tostring(value) end
    return ''
end

local function writeSnapshot(force)
    local now = os.time()
    -- Latido: aunque no haya notas, se escribe cada segundo para que el HUD
    -- siga considerando vivo el puente (la app lo da por perdido a los 3 s).
    if not force and now == lastWrite then return end
    lastWrite = now

    local hits = intVar('hits', 0)
    local misses = intVar('misses', 0)
    local combo = intVar('combo', 0)
    local score = intVar('score', 0)
    local accuracy = number(intVar('accuracy', 0) * 100.0, 3)
    if combo > maxCombo then maxCombo = combo end
    seq = seq + 1

    local text = string.format(
        '{"engine":"%s","session":"%s","song":"%s","seq":%d,"combo":%d,"maxCombo":%d,'
        .. '"misses":%d,"score":%d,"accuracy":%s,"hits":%d,"ghostTaps":%d,'
        .. '"sustainDrops":%d,"updatedAt":"%s"}',
        ENGINE,
        jsonEscape(sessionId),
        jsonEscape(songName()),
        seq,
        combo,
        maxCombo,
        misses,
        score,
        accuracy,
        hits,
        intVar('ghostTaps', 0),
        intVar('sustainDrops', 0),
        jsonEscape(os.date('%Y-%m-%dT%H:%M:%S')))

    local ok, err = pcall(function()
        saveFile(BRIDGE_PATH, text, true)
    end)

    if not ok then
        debugPrint('KeyOverlayBridge: no se pudo escribir ' .. BRIDGE_PATH .. ' -> ' .. tostring(err))
    end
end

function onCreate()
    sessionId = tostring(os.time()) .. '-' .. tostring(math.random(1000, 9999))
    seq = 0
    maxCombo = 0
    writeSnapshot(true)
end

function onSongStart()
    sessionId = tostring(os.time()) .. '-' .. tostring(math.random(1000, 9999))
    seq = 0
    maxCombo = 0
    writeSnapshot(true)
end

-- Nota acertada por el jugador. Las sostenidas llegan con isSustainNote=true y
-- no deben contar como aciertos nuevos.
function goodNoteHit(id, noteData, noteType, isSustainNote)
    if isSustainNote then return end
    writeSnapshot(true)
end

function opponentNoteHit(id, noteData, noteType, isSustainNote)
    -- No afecta al HUD del jugador, pero mantiene vivo el puente.
    writeSnapshot(false)
end

function noteMiss(id, noteData, noteType, isSustainNote)
    if isSustainNote then return end
    writeSnapshot(true)
end

function noteMissPress(direction)
    -- Pulsación fantasma con el ghost tapping desactivado.
    writeSnapshot(true)
end

function onGhostTap(key)
    -- Pulsación fantasma con el ghost tapping activado.
    writeSnapshot(true)
end

function onUpdate(elapsed)
    writeSnapshot(false)
end

function onEndSong()
    writeSnapshot(true)
end
