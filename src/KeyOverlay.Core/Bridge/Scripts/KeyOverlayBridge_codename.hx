// KeyOverlay · Puente de combo para Codename Engine (HScript)
// ------------------------------------------------------------
// Escribe combo, máximo, fallos, puntuación y precisión en un JSON que
// YetAnotherKeyStroker lee de fondo mientras juegas.
//
// Este script NO se carga solo: lo carga el data/global.hx del mod con
//
//   var ko = Script.create(Paths.script('data/scripts/KeyOverlayBridge'));
//   if (ko != null) ko.load();
//
// y se queda escuchando FlxG.signals.postUpdate, así que funciona en todas
// las canciones del mod sin tocar ninguna. Si mueves el archivo, cambia
// BRIDGE_PATH por la ruta correcta.

var BRIDGE_PATH:String = '__KEYOVERLAY_BRIDGE_PATH__';

var ENGINE:String = 'codename';
var INTERVAL:Float = 0.08;

var seq:Int = 0;
var sessionId:String = '';
var lastWriteTime:Float = -1;
var lastSong:String = '';
var maxCombo:Int = 0;
var registered:Bool = false;

function newSession():Void
{
	// Segundos desde 1970: cabe en un Int de Haxe (32 bits). Con milisegundos
	// la conversión desbordaba y el id salía negativo.
	var seconds:Int = Std.int(Date.now().getTime() / 1000);
	if (seconds < 0) seconds = -seconds;

	sessionId = Std.string(seconds) + '-' + Std.string(1000 + Std.int(Math.random() * 9000));
	seq = 0;
	maxCombo = 0;
	lastWriteTime = -1;
}

function jsonEscape(value:Dynamic):String
{
	var text:String = value == null ? '' : Std.string(value);
	text = text.split('\\').join('\\\\');
	text = text.split('"').join('\\"');
	text = text.split('\n').join('\\n');
	text = text.split('\r').join('\\r');
	text = text.split('\t').join('\\t');
	return text;
}

function songName():String
{
	try
	{
		var song = PlayState.SONG;
		if (song != null && song.meta != null && song.meta.name != null)
			return Std.string(song.meta.name);
	}
	catch (error:Dynamic) {}
	return '';
}

function sumHits(ps:Dynamic):Int
{
	var total:Int = 0;
	try
	{
		for (key in ps.hits.keys())
			total += ps.hits[key];
	}
	catch (error:Dynamic) {}
	return total;
}

function writeSnapshot(ps:Dynamic, song:String, now:Float):Void
{
	var combo:Int = 0;
	var misses:Int = 0;
	var score:Int = 0;
	var accuracy:Float = 0.0;
	var hits:Int = 0;

	try
	{
		combo = ps.combo;
		misses = ps.misses;
		score = ps.songScore;
		hits = sumHits(ps);

		// Codename da la precisión como fracción 0..1 y -1 sin notas.
		var acc:Float = ps.accuracy;
		if (acc > 0) accuracy = acc;
	}
	catch (error:Dynamic) { return; }

	if (combo > maxCombo) maxCombo = combo;

	lastWriteTime = now;
	seq += 1;

	var text:String = '{"engine":"' + ENGINE + '"'
		+ ',"session":"' + jsonEscape(sessionId) + '"'
		+ ',"song":"' + jsonEscape(song) + '"'
		+ ',"seq":' + Std.string(seq)
		+ ',"combo":' + Std.string(combo)
		+ ',"maxCombo":' + Std.string(maxCombo)
		+ ',"misses":' + Std.string(misses)
		+ ',"score":' + Std.string(score)
		+ ',"accuracy":' + Std.string(Math.round(accuracy * 10000) / 10000)
		+ ',"hits":' + Std.string(hits)
		+ ',"ghostTaps":0'
		+ ',"sustainDrops":0'
		+ ',"updatedAt":"' + jsonEscape(Date.now().toString()) + '"'
		+ '}';

	try
	{
		// safeSaveFile crea las carpetas que falten y admite rutas absolutas.
		CoolUtil.safeSaveFile(BRIDGE_PATH, text, false);
	}
	catch (error:Dynamic)
	{
		trace('KeyOverlayBridge: no se pudo escribir ' + BRIDGE_PATH + ' -> ' + Std.string(error));
	}
}

// FlxG.signals.postUpdate no envía parámetros: el callback va sin argumentos.
function onTick():Void
{
	var ps = null;
	try { ps = PlayState.instance; }
	catch (error:Dynamic) { return; }

	if (ps == null)
	{
		// En menús o resultados no se escribe nada: el overlay oculta el HUD
		// por inactividad y la siguiente canción empieza con sesión nueva.
		lastSong = '';
		return;
	}

	var song:String = songName();
	var now:Float = Date.now().getTime() / 1000.0;

	if (song != lastSong)
	{
		lastSong = song;
		newSession();
	}

	if (sessionId == '') newSession();

	if (lastWriteTime >= 0 && (now - lastWriteTime) < INTERVAL) return;
	writeSnapshot(ps, song, now);
}

// HScript no recibe postUpdate por sí mismo: se engancha a la señal de Flixel.
function register():Void
{
	if (registered) return;

	try
	{
		FlxG.signals.postUpdate.add(onTick);
		registered = true;
	}
	catch (error:Dynamic)
	{
		trace('KeyOverlayBridge: no se pudo enganchar postUpdate -> ' + Std.string(error));
	}
}

// Al cargarse desde global.hx ya deja el latido activo.
register();
