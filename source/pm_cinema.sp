// =====================================================================
//  Photo Mode CINEMA - SourceMod plugin for Left 4 Dead 2
//  Records what you do (every tick: keys held, movement, where you look,
//  weapon switches, where you are) and plays it back on a bot, so the bot
//  really does it (walks, jumps, shoots, pounces, pins...).
//
//  Local host / sv_cheats 1 games only (SourceMod needs the -insecure
//  launch option, which turns VAC off for that session).
//
//  Photo Mode's CINEMA tab drives it with these server commands:
//    pmc_rec_start <entindex>        start recording that player (you)
//    pmc_rec_stop                    stop and save as the next "takeN"
//    pmc_rec_cancel                  stop, don't save
//    pmc_play <take> <entindex> [path 0/1/2] [loop 0/1] [gear 0/1] [delay ticks] [hold 0/1] [god 0/1]
//    god (1.2, default 1): the bot takes no damage while it plays - the game's own damage switch
//    (m_takedamage 0, as god mode), put back when its take stops. (SourceMod's damage hooks
//    don't load on the current L4D2, so they aren't used.)
//                                    play a take on a bot
//                                    path: 0 off, 1 fix drift, 2 exact
//                                    delay: the bot waits at the take's start first
//                                    hold: the bot stands still when the take ends
//                                          (until pmc_stop) instead of its own AI
//    pmc_pause <0/1>                 pause / resume every playback (1.1)
//    pmc_stop [entindex]             stop one / all playbacks
//    pmc_delete <take>               delete a take of this map
//    pmc_index                       rewrite the take list file
//  It reports back through cvars (pmc_version, pmc_state, pmc_last) and the
//  file ems/photomode/cinema_takes.txt (the takes of the current map, one per
//  line: name|frames|team|class|character|x|y|z|yaw).
//
//  Takes are saved in addons/sourcemod/data/pm_cinema/<map>/takeN.pmc
// =====================================================================
#pragma semicolon 1
#pragma newdecls required

#include <sourcemod>
#include <sdktools>

#define PMC_VERSION "1.3"
#define PMC_MAGIC 0x31434D50   // "PMC1"
#define FC 14                  // cells per frame
#define MAX_PLAY 16
#define MAX_FRAMES 36000       // 20 minutes at 30 ticks a second
#define F_ATTACHED (1 << 16)   // frame flag: pinning / pinned / incapped (no path fixing)
#define DRIFT 12.0

// frame cells
enum { C_BTN = 0, C_IMP, C_FWD, C_SIDE, C_UP, C_PITCH, C_YAW, C_OX, C_OY, C_OZ, C_VX, C_VY, C_VZ, C_EXTRA };

public Plugin myinfo = {
	name = "Photo Mode CINEMA",
	author = "Photo Mode",
	description = "Record your moves and play them back on a bot",
	version = PMC_VERSION,
	url = ""
};

ConVar g_cvVersion, g_cvState, g_cvLast, g_cvEnts;

// ---- recording
bool g_Rec;
int g_RecClient;
ArrayList g_RecFrames;
ArrayList g_RecWeapons;
char g_RecLastWeapon[64];
int g_RecTeam, g_RecClass, g_RecChar;
char g_RecGear[5][64];

// ---- playback (slots)
bool g_PlayOn[MAX_PLAY];
int g_PlayUser[MAX_PLAY];
ArrayList g_PlayFrames[MAX_PLAY];
ArrayList g_PlayWeapons[MAX_PLAY];
int g_PlayPos[MAX_PLAY];
int g_PlayPath[MAX_PLAY];
bool g_PlayLoop[MAX_PLAY];
bool g_PlayGear[MAX_PLAY];
int g_PlayTeam[MAX_PLAY];
char g_PlayGearList[MAX_PLAY][5][64];
char g_PlayName[MAX_PLAY][64];
int g_PlayWait[MAX_PLAY];      // ticks left before the take starts (bot waits at its start)
bool g_PlayHold[MAX_PLAY];     // stand still at the end
bool g_PlayPlace[MAX_PLAY];    // put the bot exactly on its path next tick (after a pause)
bool g_Paused;
bool g_PlayGod[MAX_PLAY];      // 1.2: invincible while it plays
int g_PlayTD[MAX_PLAY];        // its m_takedamage before

char g_Map[64];

static const char g_AttachProps[][] = {
	"m_pounceVictim", "m_tongueVictim", "m_jockeyVictim", "m_pummelVictim", "m_carryVictim",
	"m_pounceAttacker", "m_tongueOwner", "m_jockeyAttacker", "m_pummelAttacker", "m_carryAttacker"
};

public void OnPluginStart()
{
	g_cvVersion = CreateConVar("pmc_version", PMC_VERSION, "Photo Mode CINEMA plugin version", FCVAR_DONTRECORD);
	g_cvState = CreateConVar("pmc_state", "idle", "Photo Mode CINEMA: idle / rec <frames> / play <count>", FCVAR_DONTRECORD);
	g_cvEnts = CreateConVar("pmc_ents", "", "Photo Mode CINEMA (1.3): entity indexes of the bots playing takes", FCVAR_DONTRECORD);
	g_cvLast = CreateConVar("pmc_last", "", "Photo Mode CINEMA: name of the last saved take", FCVAR_DONTRECORD);
	g_cvVersion.SetString(PMC_VERSION);

	RegServerCmd("pmc_rec_start", Cmd_RecStart);
	RegServerCmd("pmc_rec_stop", Cmd_RecStop);
	RegServerCmd("pmc_rec_cancel", Cmd_RecCancel);
	RegServerCmd("pmc_play", Cmd_Play);
	RegServerCmd("pmc_stop", Cmd_Stop);
	RegServerCmd("pmc_delete", Cmd_Delete);
	RegServerCmd("pmc_index", Cmd_Index);
	RegServerCmd("pmc_pause", Cmd_Pause);

	g_RecFrames = new ArrayList(FC);
	g_RecWeapons = new ArrayList(ByteCountToCells(64));
	for (int i = 0; i < MAX_PLAY; i++) g_PlayOn[i] = false;
	GetCurrentMap(g_Map, sizeof(g_Map));
	WriteIndex();
}

public void OnMapStart()
{
	GetCurrentMap(g_Map, sizeof(g_Map));
	g_Rec = false;
	g_Paused = false;
	for (int i = 0; i < MAX_PLAY; i++) StopSlot(i);
	g_cvState.SetString("idle");
	g_cvEnts.SetString("");
	WriteIndex();
}

// ---------------------------------------------------------------------
//  helpers
// ---------------------------------------------------------------------
bool IsAttached(int client)
{
	for (int i = 0; i < sizeof(g_AttachProps); i++) {
		if (HasEntProp(client, Prop_Send, g_AttachProps[i]) && GetEntPropEnt(client, Prop_Send, g_AttachProps[i]) > 0) return true;
	}
	if (HasEntProp(client, Prop_Send, "m_isIncapacitated") && GetEntProp(client, Prop_Send, "m_isIncapacitated") != 0) return true;
	if (HasEntProp(client, Prop_Send, "m_isHangingFromLedge") && GetEntProp(client, Prop_Send, "m_isHangingFromLedge") != 0) return true;
	return false;
}

void TakeDir(char[] path, int size)
{
	char base[PLATFORM_MAX_PATH];
	BuildPath(Path_SM, base, sizeof(base), "data/pm_cinema");
	if (!DirExists(base)) CreateDirectory(base, 511);
	BuildPath(Path_SM, path, size, "data/pm_cinema/%s", g_Map);
	if (!DirExists(path)) CreateDirectory(path, 511);
}

void TakePath(const char[] name, char[] path, int size)
{
	char dir[PLATFORM_MAX_PATH];
	TakeDir(dir, sizeof(dir));
	Format(path, size, "%s/%s.pmc", dir, name);
}

bool SafeName(const char[] name)
{
	int n = strlen(name);
	if (n == 0 || n > 60) return false;
	for (int i = 0; i < n; i++) {
		int c = name[i];
		if (!((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_' || c == '-')) return false;
	}
	return true;
}

void GearName(int weapon, char[] out, int size)
{
	out[0] = '\0';
	if (weapon <= 0 || !IsValidEntity(weapon)) return;
	char cls[64];
	GetEntityClassname(weapon, cls, sizeof(cls));
	if (StrEqual(cls, "weapon_melee")) {
		if (HasEntProp(weapon, Prop_Data, "m_strMapSetScriptName")) GetEntPropString(weapon, Prop_Data, "m_strMapSetScriptName", out, size);
		return;
	}
	if (StrContains(cls, "weapon_") == 0) strcopy(out, size, cls[7]);
	else strcopy(out, size, cls);
	if (StrEqual(out, "pistol") && HasEntProp(weapon, Prop_Send, "m_hasDualWeapons") && GetEntProp(weapon, Prop_Send, "m_hasDualWeapons") != 0) strcopy(out, size, "pistol_dual");
}

void CheatGive(int client, const char[] item)
{
	int flags = GetCommandFlags("give");
	SetCommandFlags("give", flags & ~FCVAR_CHEAT);
	FakeClientCommand(client, "give %s", item);
	SetCommandFlags("give", flags);
}

int CountPlaying()
{
	int n = 0;
	for (int i = 0; i < MAX_PLAY; i++) if (g_PlayOn[i]) n++;
	return n;
}

void UpdateState()
{
	// 1.3: which bots are playing (Photo Mode's world freeze leaves these alone)
	char ents[256];
	ents[0] = '\0';
	for (int i = 0; i < MAX_PLAY; i++) {
		if (!g_PlayOn[i]) continue;
		int c = GetClientOfUserId(g_PlayUser[i]);
		if (c > 0) Format(ents, sizeof(ents), "%s%d ", ents, c);
	}
	g_cvEnts.SetString(ents);
	if (g_Rec) return;   // (recording updates it itself)
	int n = CountPlaying();
	if (n > 0) {
		char s[32];
		Format(s, sizeof(s), g_Paused ? "pause %d" : "play %d", n);
		g_cvState.SetString(s);
	} else g_cvState.SetString("idle");
}

void StopSlot(int s)
{
	if (g_PlayOn[s] && g_PlayGod[s]) {
		int c = GetClientOfUserId(g_PlayUser[s]);
		if (c > 0 && IsClientInGame(c)) SetEntProp(c, Prop_Data, "m_takedamage", g_PlayTD[s]);
	}
	g_PlayGod[s] = false;
	g_PlayOn[s] = false;
	if (g_PlayFrames[s] != null) { delete g_PlayFrames[s]; }
	if (g_PlayWeapons[s] != null) { delete g_PlayWeapons[s]; }
}

int SlotOfClient(int client)
{
	for (int i = 0; i < MAX_PLAY; i++) if (g_PlayOn[i] && GetClientOfUserId(g_PlayUser[i]) == client) return i;
	return -1;
}

// ---------------------------------------------------------------------
//  take files
// ---------------------------------------------------------------------
bool SaveTake(const char[] name)
{
	char path[PLATFORM_MAX_PATH];
	TakePath(name, path, sizeof(path));
	File f = OpenFile(path, "wb");
	if (f == null) return false;
	int n = g_RecFrames.Length;
	f.WriteInt32(PMC_MAGIC);
	f.WriteInt32(1);
	f.WriteInt32(n);
	f.WriteInt32(g_RecTeam);
	f.WriteInt32(g_RecClass);
	f.WriteInt32(g_RecChar);
	for (int g = 0; g < 5; g++) f.WriteString(g_RecGear[g], true);
	int nw = g_RecWeapons.Length;
	f.WriteInt32(nw);
	char w[64];
	for (int i = 0; i < nw; i++) { g_RecWeapons.GetString(i, w, sizeof(w)); f.WriteString(w, true); }
	int cells[FC];
	for (int i = 0; i < n; i++) { g_RecFrames.GetArray(i, cells, FC); f.Write(cells, FC, 4); }
	delete f;
	return true;
}

// reads a take; frames / weapons are new lists the caller owns (null when only the header is wanted)
bool LoadTake(const char[] path, int &frames, int &team, int &zclass, int &chr, char gear[5][64], ArrayList &outFrames, ArrayList &outWeapons, bool full, float first[FC])
{
	File f = OpenFile(path, "rb");
	if (f == null) return false;
	int magic, ver;
	if (!f.ReadInt32(magic) || magic != PMC_MAGIC || !f.ReadInt32(ver) || ver != 1) { delete f; return false; }
	f.ReadInt32(frames); f.ReadInt32(team); f.ReadInt32(zclass); f.ReadInt32(chr);
	for (int g = 0; g < 5; g++) f.ReadString(gear[g], 64, -1);
	int nw;
	f.ReadInt32(nw);
	ArrayList wl = full ? new ArrayList(ByteCountToCells(64)) : null;
	char w[64];
	for (int i = 0; i < nw; i++) { f.ReadString(w, sizeof(w), -1); if (wl != null) wl.PushString(w); }
	int cells[FC];
	ArrayList fl = full ? new ArrayList(FC) : null;
	for (int i = 0; i < frames; i++) {
		if (f.Read(cells, FC, 4) != FC) break;
		if (i == 0) for (int k = 0; k < FC; k++) first[k] = view_as<float>(cells[k]);
		if (fl == null) break;
		fl.PushArray(cells, FC);
	}
	delete f;
	if (full) {
		if (fl.Length == 0) { delete fl; delete wl; return false; }
		frames = fl.Length;
		outFrames = fl; outWeapons = wl;
	}
	return true;
}

int NextTakeNumber()
{
	char dir[PLATFORM_MAX_PATH], file[PLATFORM_MAX_PATH];
	TakeDir(dir, sizeof(dir));
	int best = 0;
	DirectoryListing dl = OpenDirectory(dir);
	if (dl == null) return 1;
	FileType ft;
	while (dl.GetNext(file, sizeof(file), ft)) {
		if (ft != FileType_File || StrContains(file, "take") != 0) continue;
		int n = StringToInt(file[4]);
		if (n > best) best = n;
	}
	delete dl;
	return best + 1;
}

// ems/photomode/cinema_takes.txt : this map's takes, oldest first
void WriteIndex()
{
	char dir[PLATFORM_MAX_PATH], file[PLATFORM_MAX_PATH], path[PLATFORM_MAX_PATH];
	TakeDir(dir, sizeof(dir));
	ArrayList nums = new ArrayList();
	DirectoryListing dl = OpenDirectory(dir);
	if (dl != null) {
		FileType ft;
		while (dl.GetNext(file, sizeof(file), ft)) {
			if (ft != FileType_File || StrContains(file, "take") != 0 || StrContains(file, ".pmc") < 0) continue;
			nums.Push(StringToInt(file[4]));
		}
		delete dl;
	}
	nums.Sort(Sort_Ascending, Sort_Integer);
	if (!DirExists("ems")) CreateDirectory("ems", 511);
	if (!DirExists("ems/photomode")) CreateDirectory("ems/photomode", 511);
	File out = OpenFile("ems/photomode/cinema_takes.txt", "w");
	if (out == null) { delete nums; return; }
	int written = 0;
	for (int i = 0; i < nums.Length && written < 150; i++) {
		char name[64];
		Format(name, sizeof(name), "take%d", nums.Get(i));
		Format(path, sizeof(path), "%s/%s.pmc", dir, name);
		int frames, team, zclass, chr;
		char gear[5][64];
		float first[FC];
		ArrayList a, b;
		if (!LoadTake(path, frames, team, zclass, chr, gear, a, b, false, first)) continue;
		out.WriteLine("%s|%d|%d|%d|%d|%.1f|%.1f|%.1f|%.1f", name, frames, team, zclass, chr, first[C_OX], first[C_OY], first[C_OZ], first[C_YAW]);
		written++;
	}
	delete out;
	delete nums;
}

// ---------------------------------------------------------------------
//  commands
// ---------------------------------------------------------------------
// local host / sv_cheats 1 games only (same rule as Photo Mode)
bool Allowed()
{
	ConVar ch = FindConVar("sv_cheats");
	if (IsDedicatedServer() || ch == null || !ch.BoolValue) {
		PrintToServer("[CINEMA] only works on a game you host with sv_cheats 1");
		return false;
	}
	return true;
}

public Action Cmd_RecStart(int args)
{
	if (!Allowed()) return Plugin_Handled;
	int client = args >= 1 ? GetCmdArgInt(1) : 0;
	if (client < 1 || client > MaxClients || !IsClientInGame(client)) {
		client = 0;
		for (int i = 1; i <= MaxClients; i++) if (IsClientInGame(i) && !IsFakeClient(i)) { client = i; break; }
	}
	if (client == 0) { PrintToServer("[CINEMA] no player to record"); return Plugin_Handled; }
	g_RecFrames.Clear();
	g_RecWeapons.Clear();
	g_RecLastWeapon[0] = '\0';
	g_RecClient = client;
	g_RecTeam = GetClientTeam(client);
	g_RecClass = HasEntProp(client, Prop_Send, "m_zombieClass") ? GetEntProp(client, Prop_Send, "m_zombieClass") : 0;
	g_RecChar = HasEntProp(client, Prop_Send, "m_survivorCharacter") ? GetEntProp(client, Prop_Send, "m_survivorCharacter") : 0;
	for (int g = 0; g < 5; g++) GearName(g_RecTeam == 2 ? GetPlayerWeaponSlot(client, g) : -1, g_RecGear[g], 64);
	g_Rec = true;
	g_cvState.SetString("rec 0");
	PrintToServer("[CINEMA] recording %N", client);
	return Plugin_Handled;
}

public Action Cmd_RecStop(int args)
{
	if (!g_Rec) { PrintToServer("[CINEMA] not recording"); return Plugin_Handled; }
	g_Rec = false;
	int n = g_RecFrames.Length;
	if (n < 5) {
		g_cvLast.SetString("");
		PrintToServer("[CINEMA] too short, not saved");
	} else {
		char name[64];
		Format(name, sizeof(name), "take%d", NextTakeNumber());
		if (SaveTake(name)) {
			g_cvLast.SetString(name);
			PrintToServer("[CINEMA] saved %s (%d frames)", name, n);
		} else PrintToServer("[CINEMA] could not save the take");
	}
	g_RecFrames.Clear();
	UpdateState();
	WriteIndex();
	return Plugin_Handled;
}

public Action Cmd_RecCancel(int args)
{
	g_Rec = false;
	g_RecFrames.Clear();
	UpdateState();
	return Plugin_Handled;
}

public Action Cmd_Play(int args)
{
	if (!Allowed()) return Plugin_Handled;
	if (args < 2) { PrintToServer("usage: pmc_play <take> <entindex> [path 0/1/2] [loop 0/1] [gear 0/1]"); return Plugin_Handled; }
	char name[64];
	GetCmdArg(1, name, sizeof(name));
	int client = GetCmdArgInt(2);
	int path = args >= 3 ? GetCmdArgInt(3) : 1;
	bool loop = args >= 4 ? GetCmdArgInt(4) != 0 : false;
	bool gear = args >= 5 ? GetCmdArgInt(5) != 0 : true;
	int delay = args >= 6 ? GetCmdArgInt(6) : 0;
	bool hold = args >= 7 ? GetCmdArgInt(7) != 0 : false;
	bool god = args >= 8 ? GetCmdArgInt(8) != 0 : true;
	if (delay < 0) delay = 0;
	if (!SafeName(name)) { PrintToServer("[CINEMA] bad take name"); return Plugin_Handled; }
	if (client < 1 || client > MaxClients || !IsClientInGame(client) || !IsFakeClient(client) || !IsPlayerAlive(client)) {
		PrintToServer("[CINEMA] %d is not a living bot", client);
		return Plugin_Handled;
	}
	char file[PLATFORM_MAX_PATH];
	TakePath(name, file, sizeof(file));
	int frames, team, zclass, chr;
	char gl[5][64];
	float first[FC];
	ArrayList fl, wl;
	if (!LoadTake(file, frames, team, zclass, chr, gl, fl, wl, true, first)) { PrintToServer("[CINEMA] could not load %s", name); return Plugin_Handled; }
	int s = SlotOfClient(client);
	if (s < 0) for (int i = 0; i < MAX_PLAY; i++) if (!g_PlayOn[i]) { s = i; break; }
	if (s < 0) { delete fl; delete wl; PrintToServer("[CINEMA] too many playbacks at once"); return Plugin_Handled; }
	StopSlot(s);
	g_PlayOn[s] = true;
	g_PlayUser[s] = GetClientUserId(client);
	g_PlayFrames[s] = fl;
	g_PlayWeapons[s] = wl;
	g_PlayPos[s] = 0;
	g_PlayPath[s] = path;
	g_PlayLoop[s] = loop;
	g_PlayGear[s] = gear;
	g_PlayTeam[s] = team;
	g_PlayWait[s] = delay;
	g_PlayHold[s] = hold;
	g_PlayPlace[s] = false;
	g_PlayGod[s] = god;
	if (god) { g_PlayTD[s] = GetEntProp(client, Prop_Data, "m_takedamage"); if (g_PlayTD[s] == 0) g_PlayTD[s] = 2; SetEntProp(client, Prop_Data, "m_takedamage", 0); }
	strcopy(g_PlayName[s], 64, name);
	for (int g = 0; g < 5; g++) strcopy(g_PlayGearList[s][g], 64, gl[g]);
	GiveGear(s, client);
	UpdateState();
	PrintToServer("[CINEMA] playing %s on %N (%d frames)", name, client, frames);
	return Plugin_Handled;
}

void GiveGear(int s, int client)
{
	if (!g_PlayGear[s] || g_PlayTeam[s] != 2 || GetClientTeam(client) != 2) return;
	char have[64];
	for (int g = 0; g < 5; g++) {
		if (g_PlayGearList[s][g][0] == '\0') continue;
		GearName(GetPlayerWeaponSlot(client, g), have, sizeof(have));
		if (StrEqual(have, g_PlayGearList[s][g])) continue;
		if (StrEqual(g_PlayGearList[s][g], "pistol_dual")) {
			if (!StrEqual(have, "pistol")) CheatGive(client, "pistol");
			CheatGive(client, "pistol");
		} else CheatGive(client, g_PlayGearList[s][g]);
	}
}

public Action Cmd_Stop(int args)
{
	int client = args >= 1 ? GetCmdArgInt(1) : 0;
	for (int i = 0; i < MAX_PLAY; i++) {
		if (!g_PlayOn[i]) continue;
		if (client == 0 || GetClientOfUserId(g_PlayUser[i]) == client) StopSlot(i);
	}
	UpdateState();
	return Plugin_Handled;
}

public Action Cmd_Delete(int args)
{
	char name[64], path[PLATFORM_MAX_PATH];
	GetCmdArg(1, name, sizeof(name));
	if (!SafeName(name)) return Plugin_Handled;
	TakePath(name, path, sizeof(path));
	if (FileExists(path)) DeleteFile(path);
	WriteIndex();
	return Plugin_Handled;
}

public Action Cmd_Pause(int args)
{
	bool p = args >= 1 ? GetCmdArgInt(1) != 0 : !g_Paused;
	if (g_Paused && !p) for (int i = 0; i < MAX_PLAY; i++) if (g_PlayOn[i]) g_PlayPlace[i] = true;
	g_Paused = p;
	UpdateState();
	return Plugin_Handled;
}

public Action Cmd_Index(int args)
{
	WriteIndex();
	return Plugin_Handled;
}

// ---------------------------------------------------------------------
//  every tick, for every player
// ---------------------------------------------------------------------
public Action OnPlayerRunCmd(int client, int &buttons, int &impulse, float vel[3], float angles[3], int &weapon, int &subtype, int &cmdnum, int &tickcount, int &seed, int mouse[2])
{
	// recording (you)
	if (g_Rec && client == g_RecClient) {
		if (!IsClientInGame(client) || !IsPlayerAlive(client) || GetClientTeam(client) != g_RecTeam || g_RecFrames.Length >= MAX_FRAMES) {
			Cmd_RecStop(0);
		} else {
			int cells[FC];
			float org[3], v[3];
			GetClientAbsOrigin(client, org);
			GetEntPropVector(client, Prop_Data, "m_vecVelocity", v);
			cells[C_BTN] = buttons;
			cells[C_IMP] = impulse;
			cells[C_FWD] = view_as<int>(vel[0]);
			cells[C_SIDE] = view_as<int>(vel[1]);
			cells[C_UP] = view_as<int>(vel[2]);
			cells[C_PITCH] = view_as<int>(angles[0]);
			cells[C_YAW] = view_as<int>(angles[1]);
			cells[C_OX] = view_as<int>(org[0]);
			cells[C_OY] = view_as<int>(org[1]);
			cells[C_OZ] = view_as<int>(org[2]);
			cells[C_VX] = view_as<int>(v[0]);
			cells[C_VY] = view_as<int>(v[1]);
			cells[C_VZ] = view_as<int>(v[2]);
			int extra = 0;
			int w = GetEntPropEnt(client, Prop_Send, "m_hActiveWeapon");
			char cls[64];
			if (w > 0 && IsValidEntity(w)) GetEntityClassname(w, cls, sizeof(cls));
			if (cls[0] != '\0' && !StrEqual(cls, g_RecLastWeapon)) {
				strcopy(g_RecLastWeapon, sizeof(g_RecLastWeapon), cls);
				int idx = g_RecWeapons.FindString(cls);
				if (idx < 0) idx = g_RecWeapons.PushString(cls);
				extra |= (idx + 1) & 0xFFFF;
			}
			if (IsAttached(client)) extra |= F_ATTACHED;
			cells[C_EXTRA] = extra;
			g_RecFrames.PushArray(cells, FC);
			if (g_RecFrames.Length % 15 == 0) {
				char s[32];
				Format(s, sizeof(s), "rec %d", g_RecFrames.Length);
				g_cvState.SetString(s);
			}
		}
	}

	// playback (bots)
	if (!IsFakeClient(client)) return Plugin_Continue;
	int s = SlotOfClient(client);
	if (s < 0) return Plugin_Continue;
	if (!IsPlayerAlive(client)) { StopSlot(s); UpdateState(); return Plugin_Continue; }
	if (g_PlayGod[s] && GetEntProp(client, Prop_Data, "m_takedamage") != 0) SetEntProp(client, Prop_Data, "m_takedamage", 0);   // (kept on)
	ArrayList fl = g_PlayFrames[s];
	int f[FC];
	// paused: the bot does nothing (Photo Mode's freeze holds it in place)
	// 1.3: a bot Photo Mode has frozen (movetype none) counts as paused too: it is never
	// teleported while frozen, and snaps back onto its path the moment it is let go.
	bool frozenByPM = GetEntityMoveType(client) == MOVETYPE_NONE;
	if (frozenByPM) g_PlayPlace[s] = true;
	if (g_Paused || frozenByPM) {
		int cur = g_PlayPos[s] < fl.Length ? g_PlayPos[s] : fl.Length - 1;
		fl.GetArray(cur, f, FC);
		buttons = IsAttached(client) ? f[C_BTN] : (f[C_BTN] & IN_DUCK);
		impulse = 0;
		vel[0] = 0.0; vel[1] = 0.0; vel[2] = 0.0;
		return Plugin_Changed;
	}
	// waiting for its start time / finished and standing still: hold the pose at frame 0 / the last frame
	bool ended = g_PlayPos[s] >= fl.Length;
	if (ended && g_PlayLoop[s]) { g_PlayPos[s] = 0; ended = false; }
	if (ended && !g_PlayHold[s]) { StopSlot(s); UpdateState(); return Plugin_Continue; }
	if (g_PlayWait[s] > 0 || ended) {
		fl.GetArray(ended ? fl.Length - 1 : 0, f, FC);
		float ho[3], ha[3], zero[3];
		ho[0] = view_as<float>(f[C_OX]); ho[1] = view_as<float>(f[C_OY]); ho[2] = view_as<float>(f[C_OZ]);
		ha[0] = view_as<float>(f[C_PITCH]); ha[1] = view_as<float>(f[C_YAW]); ha[2] = 0.0;
		if (!IsAttached(client)) {
			float cur[3];
			GetClientAbsOrigin(client, cur);
			if (GetVectorDistance(cur, ho) > 2.0) TeleportEntity(client, ho, ha, zero);
			else TeleportEntity(client, NULL_VECTOR, ha, NULL_VECTOR);
		}
		buttons = IsAttached(client) ? f[C_BTN] : (f[C_BTN] & IN_DUCK);
		impulse = 0;
		vel[0] = 0.0; vel[1] = 0.0; vel[2] = 0.0;
		angles[0] = ha[0]; angles[1] = ha[1]; angles[2] = 0.0;
		if (g_PlayWait[s] > 0) g_PlayWait[s]--;
		return Plugin_Changed;
	}
	fl.GetArray(g_PlayPos[s], f, FC);
	float org[3], v[3], ang[3];
	org[0] = view_as<float>(f[C_OX]); org[1] = view_as<float>(f[C_OY]); org[2] = view_as<float>(f[C_OZ]);
	v[0] = view_as<float>(f[C_VX]); v[1] = view_as<float>(f[C_VY]); v[2] = view_as<float>(f[C_VZ]);
	ang[0] = view_as<float>(f[C_PITCH]); ang[1] = view_as<float>(f[C_YAW]); ang[2] = 0.0;

	bool place = g_PlayPos[s] == 0 || g_PlayPath[s] == 2 || g_PlayPlace[s];
	g_PlayPlace[s] = false;
	if (!place && g_PlayPath[s] == 1 && (f[C_EXTRA] & F_ATTACHED) == 0 && !IsAttached(client)) {
		float cur[3];
		GetClientAbsOrigin(client, cur);
		if (GetVectorDistance(cur, org) > DRIFT) place = true;
	}
	if (place) TeleportEntity(client, org, ang, v);
	else TeleportEntity(client, NULL_VECTOR, ang, NULL_VECTOR);

	int wev = f[C_EXTRA] & 0xFFFF;
	if (wev > 0 && g_PlayWeapons[s] != null && wev - 1 < g_PlayWeapons[s].Length) {
		char cls[64];
		g_PlayWeapons[s].GetString(wev - 1, cls, sizeof(cls));
		for (int g = 0; g < 5; g++) {
			int w = GetPlayerWeaponSlot(client, g);
			if (w <= 0) continue;
			char have[64];
			GetEntityClassname(w, have, sizeof(have));
			if (StrEqual(have, cls)) { weapon = w; break; }
		}
	}

	buttons = f[C_BTN];
	impulse = f[C_IMP];
	vel[0] = view_as<float>(f[C_FWD]);
	vel[1] = view_as<float>(f[C_SIDE]);
	vel[2] = view_as<float>(f[C_UP]);
	angles[0] = ang[0];
	angles[1] = ang[1];
	angles[2] = 0.0;
	g_PlayPos[s]++;
	return Plugin_Changed;
}
