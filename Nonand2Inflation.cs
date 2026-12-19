// Nonand2 Inflation: Star Rail style number inflation for nonand2 (BepInEx 6, IL2CPP).
//
// Every fighter gets a factor F = Base * Growth^(level - 1). Max HP, max SAN, attack and defense
// are multiplied by the fighter's own F where the game reads them (ActorInfo getters), so the
// whole damage pipeline, the HUD and the damage numbers work with the inflated values.
// Values that are written into skills as plain numbers ("100 + 10% of max HP", SAN costs, ...)
// are multiplied by the F of whoever uses the skill, so they keep their vanilla weight.
//
// Allies use their real level. Most enemies are "level 1" in the game data and get their strength
// from hand-made attributes, so an enemy's level is worked out from its attribute total: the level
// at which the main character has the same total.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes;

namespace Nonand2Inflation
{
    [BepInPlugin(Id, "Nonand2 Inflation", Version)]
    public class Plugin : BasePlugin
    {
        public const string Id = "com.ymd3bro.nonand2.inflation";
        public const string Version = "0.2.0";

        internal static ManualLogSource L;
        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<float> Base;
        internal static ConfigEntry<float> Growth;
        internal static ConfigEntry<float> LevelCap;
        internal static ConfigEntry<bool> EnemyLevelFromStats;
        internal static ConfigEntry<float> StatsAtLevel1;
        internal static ConfigEntry<float> StatsPerLevel;
        internal static ConfigEntry<float> EnemyLevelBonus;
        internal static ConfigEntry<float> MaxLevelGap;
        internal static ConfigEntry<bool> Separators;
        internal static ConfigEntry<bool> LogFighters;
        internal static ConfigEntry<bool> DumpSkillData;

        public override void Load()
        {
            L = Log;
            Enabled = Config.Bind("General", "Enabled", true, "Turn the whole mod on or off (restart the game after changing).");
            Base = Config.Bind("Scale", "BaseMultiplier", 100f, "Multiplier at level 1. HP, SAN, attack, defense and every damage number start this many times higher.");
            Growth = Config.Bind("Scale", "GrowthPerLevel", 1.12f, "Extra multiplier for each level above 1 (1.12 = +12% per level, about x146 at level 45). 1 = no level scaling.");
            LevelCap = Config.Bind("Scale", "LevelCap", 50f, "Levels above this count as this level. The game shows numbers as 32-bit integers: keep (BaseMultiplier x GrowthPerLevel^(LevelCap-1)) below about 30000 so that boss HP stays under 2 billion.");
            Separators = Config.Bind("Display", "ThousandsSeparators", true, "Show damage and healing numbers as 1,234,567 (only when the game's number font has a comma).");
            EnemyLevelFromStats = Config.Bind("Enemies", "LevelFromAttributes", true, "true: an enemy's level is the level at which the main character has the same attribute total. false: use the level written in the battle data (most enemies are level 1 there).");
            StatsAtLevel1 = Config.Bind("Enemies", "AttributeTotalAtLevel1", 300f, "Attribute total of the main character at level 1.");
            StatsPerLevel = Config.Bind("Enemies", "AttributeTotalPerLevel", 8.2f, "Attribute total the main character gains per level (growth 7.2 + 1 free point).");
            EnemyLevelBonus = Config.Bind("Enemies", "LevelBonus", 0f, "Added to every enemy's level. Raise it to make enemies tougher, lower it (negative) to make them weaker.");
            MaxLevelGap = Config.Bind("Enemies", "MaxLevelGap", 3f,"An enemy's level is kept within this many levels of the main character's level. 0 = enemies always match your level (vanilla balance, only bigger numbers). -1 = no limit.");
            LogFighters = Config.Bind("Debug", "LogFighters", true, "Write each fighter's level, factor and inflated stats to the BepInEx log when it is created.");
            DumpSkillData = Config.Bind("Debug", "DumpSkillData", false, "Write every skill node and its numbers to BepInEx/nonand2-inflation-skills.txt once after start.");

            if (!Enabled.Value && !DumpSkillData.Value)
            {
                L.LogInfo("Disabled in the config file.");
                return;
            }
            var h = new Harmony(Id);
            if (Enabled.Value) Patches.Apply(h);
            if (DumpSkillData.Value) SkillDump.Install(h);
            L.LogInfo("Ready. Base x" + Base.Value.ToString(CultureInfo.InvariantCulture) + ", growth x" + Growth.Value.ToString(CultureInfo.InvariantCulture) + " per level. " + Patches.Summary());
        }
    }

    internal static class Scale
    {
        // SecondaryAttributeType values that this mod inflates
        public const int MaxHP = 0, HP = 1, MaxSAN = 2, SAN = 3, AP = 5, Defense = 7;

        static readonly Dictionary<IntPtr, float> cache = new Dictionary<IntPtr, float>();
        static readonly Dictionary<int, float> allyFactors = new Dictionary<int, float>();
        [ThreadStatic] static bool computing;

        public static bool IsInflated(int secondaryAttribute)
        {
            return secondaryAttribute == MaxHP || secondaryAttribute == HP || secondaryAttribute == MaxSAN
                || secondaryAttribute == SAN || secondaryAttribute == AP || secondaryAttribute == Defense;
        }

        public static float ForLevel(float level)
        {
            if (level < 1f) level = 1f;
            float cap = Plugin.LevelCap.Value;
            if (cap >= 1f && level > cap) level = cap;
            return Plugin.Base.Value * (float)Math.Pow(Plugin.Growth.Value, level - 1f);
        }

        public static void Forget(ActorInfo a)
        {
            if (a != null) cache.Remove(a.Pointer);
        }

        public static float Of(ActorInfo a)
        {
            if (a == null) return 1f;
            IntPtr p = a.Pointer;
            if (p == IntPtr.Zero) return 1f;
            float f;
            if (cache.TryGetValue(p, out f)) return f;
            if (computing) return 1f;        // never recurse through our own getter patches
            computing = true;
            try
            {
                float level = EffectiveLevel(a);
                f = ForLevel(level);
                cache[p] = f;
                if (a.type == ActorType.Ally) allyFactors[a.id] = f;
                if (Plugin.LogFighters.Value)
                {
                    Plugin.L.LogInfo(string.Format(CultureInfo.InvariantCulture,
                        "{0} id {1} data-lv {2} -> level {3:0.#}, x{4:0.#}", a.type, a.id, a.lv, level, f));
                }
            }
            catch (Exception e)
            {
                f = 1f;
                Plugin.L.LogWarning("Factor failed: " + e.Message);
            }
            finally { computing = false; }
            return f;
        }

        static float EffectiveLevel(ActorInfo a)
        {
            float lv = a.lv;
            if (a.type == ActorType.Ally)
            {
                // the fighter object can outlive a level up during an exploration: ask the roster
                try
                {
                    var model = CharacterModel.Instance;
                    var info = model != null ? model.GetCharacterInfo(a.id) : null;
                    if (info != null && info.lv > lv) lv = info.lv;
                }
                catch { }
                return lv;
            }
            if (Plugin.EnemyLevelFromStats.Value && a.attributeManager != null)
            {
                float total = a.Strength + a.Intelligence + a.Agility + a.Constitution + a.Willpower + a.Charisma;
                if (total > 0f && Plugin.StatsPerLevel.Value > 0.01f)
                    lv = 1f + (total - Plugin.StatsAtLevel1.Value) / Plugin.StatsPerLevel.Value;
            }
            lv += Plugin.EnemyLevelBonus.Value;
            // An enemy's attributes already make it weak or strong. Without a limit a boss with
            // twice the player's attributes would also get a factor several times the player's,
            // so the enemy's level stays within a few levels of the main character's.
            float gap = Plugin.MaxLevelGap.Value;
            float player = PlayerLevel();
            if (gap >= 0f && player >= 1f)
            {
                if (lv > player + gap) lv = player + gap;
                if (lv < player - gap) lv = player - gap;
            }
            return lv < 1f ? 1f : lv;
        }

        static float PlayerLevel()
        {
            try
            {
                var model = CharacterModel.Instance;
                var p = model != null ? model.Player : null;
                if (p != null) return p.lv;
            }
            catch { }
            return 0f;
        }

        // Factor for something that happens to an ally outside a skill (exploration events).
        public static float OfAllyId(int id)
        {
            try
            {
                var lm = LevelModel.Instance;
                var actor = lm != null ? lm.GetActor(id) : null;
                if (actor != null) return Of(actor);
            }
            catch { }
            float f;
            return allyFactors.TryGetValue(id, out f) ? f : Party();
        }

        public static float Party()
        {
            try
            {
                var lm = LevelModel.Instance;
                var actors = lm != null ? lm.Actors : null;
                if (actors != null && actors.Count > 0)
                {
                    float sum = 0f;
                    for (int i = 0; i < actors.Count; i++) sum += Of(actors[i]);
                    return sum / actors.Count;
                }
            }
            catch { }
            if (allyFactors.Count == 0) return ForLevel(1f);
            float s = 0f;
            foreach (var v in allyFactors.Values) s += v;
            return s / allyFactors.Count;
        }
    }

    internal static class Patches
    {
        static int ok, failed;
        static Harmony harmony;

        public static string Summary() { return ok + " hooks installed" + (failed > 0 ? ", " + failed + " FAILED (see warnings above)" : "") + "."; }

        static MethodInfo Mine(string name) { return typeof(Patches).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public); }

        static void Hook(MethodBase target, string prefix, string postfix, string what)
        {
            try
            {
                if (target == null) throw new Exception("method not found");
                harmony.Patch(target, prefix != null ? new HarmonyMethod(Mine(prefix)) : null, postfix != null ? new HarmonyMethod(Mine(postfix)) : null);
                ok++;
            }
            catch (Exception e)
            {
                failed++;
                Plugin.L.LogWarning("Hook failed: " + what + " (" + e.Message + ")");
            }
        }

        static MethodInfo M(Type t, string name, params Type[] args) { return AccessTools.Method(t, name, args); }

        public static void Apply(Harmony h)
        {
            harmony = h;
            Type A = typeof(ActorInfo);

            // ---- the four inflated stats, where every reader gets them
            // (get_MaxHP shares its code with GetMaxHPWithWithExtraRate: one hook covers both)
            Hook(AccessTools.PropertyGetter(A, "MaxHP"), null, "PostStat", "ActorInfo.MaxHP");
            Hook(AccessTools.PropertyGetter(A, "MaxSAN"), null, "PostStat", "ActorInfo.MaxSAN");
            Hook(AccessTools.PropertyGetter(A, "AP"), null, "PostStat", "ActorInfo.AP");
            Hook(AccessTools.PropertyGetter(A, "Defense"), null, "PostStat", "ActorInfo.Defense");
            Hook(M(A, "GetSecondaryAttribute", typeof(SecondaryAttributeType)), null, "PostSecondary", "ActorInfo.GetSecondaryAttribute");

            // ---- a fighter object is new or was refreshed: forget its cached factor
            Hook(M(A, "Init"), "PreForget", null, "ActorInfo.Init");
            Hook(M(A, "LoadAllyDynamicInfo"), null, "PostReload", "ActorInfo.LoadAllyDynamicInfo");

            // ---- "X% of another stat" modifiers would be inflated twice
            Hook(M(typeof(AttributeBasedModifier), "Apply", typeof(float)), null, "PostAttributeBased", "AttributeBasedModifier.Apply");

            // ---- SAN cost of skills (a plain number in the skill data)
            Hook(M(typeof(Skill), "GetActualSanCost", typeof(ActorInfo)), null, "PostSanCost", "Skill.GetActualSanCost");

            // ---- plain numbers inside skill nodes
            Type AI = typeof(ActorInfo);
            // Not hooked on purpose:
            //  * SkillEffectDamageNode.ExecuteWithTriggerDamage starts with "test rdx,rdx / je", and a
            //    detour over a conditional jump in the first bytes has crashed this game before.
            //  * the two-argument Execute of the buff nodes is one shared stub for 57 classes that
            //    only forwards to the three-argument Execute, which is hooked instead.
            NodeHook(typeof(SkillEffectDamageNode), "Execute", 0, AI, AI);
            NodeHook(typeof(SkillEffectAttackBasedSanDamageNode), "Execute", 0, AI, AI);
            NodeHook(typeof(SkillEffectHealNode), "Execute", 0, AI, AI);
            NodeHook(typeof(SkillEffectHatredDamageNode), "Execute", 0, AI, AI);
            NodeHook(typeof(SkillEffectPurgeAndDamageNode), "Execute", 0, AI, AI);
            NodeHook(typeof(SkillEffectSanStealNode), "Execute", 0, AI, AI);
            NodeHook(typeof(SkillEffectFightBackNode), "ExecuteBuiltInDamage", 0, AI, AI);
            NodeHook(typeof(SkillEffectModifyAttributeNode), "Execute", 0, AI, AI, AI);
            NodeHook(typeof(SkillEffectAdjustShieldTypeValueNode), "Execute", 0, AI, AI);
            NodeHook(typeof(ShiledNode), "GetValue", 0, AI, AI);
            NodeHook(typeof(ShieldWithCasterMaxHPNode), "GetValue", 0, AI, AI);
            NodeHook(typeof(RecoveryBuffNode), "Execute", 0, AI, AI);
            NodeHook(typeof(MarkerBuffNode), "Execute", 0, AI, AI, typeof(bool));
            NodeHook(typeof(BuffLayerFromBuffNode), "Execute", 0, AI, AI, typeof(bool));
            NodeHook(typeof(BlackMistInfectionBuffNode), "Execute", 0, AI, AI, typeof(bool));
            NodeHook(typeof(ProtectionBuffNode), "Execute", 0, AI, AI);
            NodeHook(typeof(DamageModifierNode), "GetModifier", 1, AI, AI, typeof(string));

            // ---- exploration events that hurt the party by a plain number
            Type Y = typeof(LevelYarnCommand);
            Hook(M(Y, "lv_damage_character_hp", typeof(int), typeof(float), typeof(float)), "PreLvOne", null, "lv_damage_character_hp");
            Hook(M(Y, "lv_damage_character_san", typeof(int), typeof(float), typeof(float)), "PreLvOne", null, "lv_damage_character_san");
            Hook(M(Y, "lv_random_damage_character_hp", typeof(float), typeof(float)), "PreLvParty", null, "lv_random_damage_character_hp");
            Hook(M(Y, "lv_random_damage_character_san", typeof(float), typeof(float)), "PreLvParty", null, "lv_random_damage_character_san");
            Hook(M(Y, "lv_damage_all_character_hp", typeof(float), typeof(float)), "PreLvParty", null, "lv_damage_all_character_hp");
            Hook(M(Y, "lv_damage_all_character_san", typeof(float), typeof(float)), "PreLvParty", null, "lv_damage_all_character_san");

            // ---- the one item with a plain number: Candy Pot, +150 SAN
            Hook(M(typeof(CombatManager), "PlayerUseItem", typeof(int)), "PreItem", "PostItem", "CombatManager.PlayerUseItem");
            Hook(M(typeof(LevelItemPanel), "UseSingleItem", typeof(int), typeof(int)), "PreItem", "PostItem", "LevelItemPanel.UseSingleItem");
            Hook(M(typeof(LevelItemPanel), "UseMultiItem", typeof(int)), "PreItem", "PostItem", "LevelItemPanel.UseMultiItem");
            Hook(M(A, "ItemHealSAN", typeof(float)), "PreItemHealSan", null, "ActorInfo.ItemHealSAN");

            // ---- 1234567 -> 1,234,567 on the numbers that fly up in battle
            // (BaseFloating.SetString itself is an empty stub shared by 1323 methods: never hook it)
            if (Plugin.Separators.Value)
            {
                foreach (Type ft in new[] { typeof(Combat.Floatings.DamagePhysical), typeof(Combat.Floatings.DamageMagical),
                    typeof(Combat.Floatings.DamageTrue), typeof(Combat.Floatings.DamageSan),
                    typeof(Combat.Floatings.HealHp), typeof(Combat.Floatings.HealSan) })
                    Hook(M(ft, "SetString", typeof(float), typeof(bool)), null, "PostFloatingNumber", ft.Name + ".SetString");
            }
        }

        // ------------------------------------------------------------------ display

        static readonly System.Text.RegularExpressions.Regex longNumber = new System.Text.RegularExpressions.Regex(@"\d{4,}");
        static readonly Dictionary<IntPtr, bool> fontHasComma = new Dictionary<IntPtr, bool>();

        public static void PostFloatingNumber(object __instance)
        {
            try
            {
                var p = P(__instance, "text");
                var label = p != null ? p.GetValue(__instance, null) as TMPro.TMP_Text : null;
                if (label == null) return;
                string s = label.text;
                if (string.IsNullOrEmpty(s) || !longNumber.IsMatch(s)) return;
                var font = label.font;
                if (font == null) return;
                bool has;
                if (!fontHasComma.TryGetValue(font.Pointer, out has))
                {
                    has = font.HasCharacter(',', true, false);
                    fontHasComma[font.Pointer] = has;
                    if (!has) Plugin.L.LogInfo("The number font '" + font.name + "' has no comma: separators are off for it.");
                }
                if (!has) return;
                label.text = longNumber.Replace(s, m => long.Parse(m.Value, CultureInfo.InvariantCulture).ToString("#,0", CultureInfo.InvariantCulture));
            }
            catch (Exception e)
            {
                Plugin.L.LogWarning("Number format failed: " + e.Message);
            }
        }

        // ------------------------------------------------------------------ stats

        public static void PostStat(ActorInfo __instance, ref float __result)
        {
            __result *= Scale.Of(__instance);
        }

        public static void PostSecondary(ActorInfo __instance, SecondaryAttributeType __0, ref float __result)
        {
            int a = (int)__0;
            if (a == Scale.MaxHP || a == Scale.MaxSAN || a == Scale.AP || a == Scale.Defense)
                __result *= Scale.Of(__instance);
        }

        public static void PreForget(ActorInfo __instance)
        {
            Scale.Forget(__instance);
        }

        public static void PostReload(ActorInfo __instance)
        {
            Scale.Forget(__instance);
        }

        // result = base + percentage * (stat of the owner). When that stat is an inflated one and the
        // result feeds a stat that is inflated again when read, take the factor out of the added part.
        public static void PostAttributeBased(AttributeBasedModifier __instance, float __0, ref float __result)
        {
            try
            {
                if (!Scale.IsInflated((int)__instance.sourceAttribute)) return;
                ActorInfo owner = __instance._owner;
                if (owner == null) return;
                float f = Scale.Of(owner);
                if (f > 0f) __result = __0 + (__result - __0) / f;
            }
            catch { }
        }

        // cost = plain number + percentage * current SAN: only the plain number needs the factor
        public static void PostSanCost(Skill __instance, ActorInfo __0, ref float __result)
        {
            try
            {
                if (__0 == null) return;
                float plain = __instance.SanCost;
                if (plain <= 0f || __result < plain) return;
                __result += plain * (Scale.Of(__0) - 1f);
            }
            catch { }
        }

        // ------------------------------------------------------------------ exploration

        public static void PreLvOne(int __0, ref float __1)
        {
            if (__1 != 0f) __1 *= Scale.OfAllyId(__0);
        }

        public static void PreLvParty(ref float __0)
        {
            if (__0 != 0f) __0 *= Scale.Party();
        }

        [ThreadStatic] static int itemDepth;

        public static void PreItem() { itemDepth++; }
        public static void PostItem() { if (itemDepth > 0) itemDepth--; }

        public static void PreItemHealSan(ActorInfo __instance, ref float __0)
        {
            if (itemDepth > 0 && Math.Abs(__0 - 150f) < 0.01f) __0 *= Scale.Of(__instance);
        }

        // ------------------------------------------------------------------ skill nodes

        // While a node runs, its plain numbers are multiplied by the factor of the fighter using it
        // and put back afterwards. "last written" lets a later call recognise a value that was not
        // put back (an exception inside the game) instead of multiplying it again.
        sealed class Field
        {
            public PropertyInfo Prop;
            public float Original, Written;
        }
        sealed class NodeState
        {
            public object Node;
            public List<Field> Fields;
        }

        static readonly Dictionary<string, float[]> lastWritten = new Dictionary<string, float[]>();
        static readonly HashSet<IntPtr> running = new HashSet<IntPtr>();
        static readonly Dictionary<Type, Dictionary<string, PropertyInfo>> props = new Dictionary<Type, Dictionary<string, PropertyInfo>>();

        static void NodeHook(Type node, string method, int casterArg, params Type[] args)
        {
            Hook(M(node, method, args), casterArg == 0 ? "PreNode0" : "PreNode1", "PostNode", node.Name + "." + method + "/" + args.Length);
        }

        public static void PreNode0(object __instance, ActorInfo __0, out object __state) { __state = Begin(__instance, __0); }
        public static void PreNode1(object __instance, ActorInfo __1, out object __state) { __state = Begin(__instance, __1); }

        public static void PostNode(object __state)
        {
            var st = __state as NodeState;
            if (st == null) return;
            try
            {
                foreach (var f in st.Fields) f.Prop.SetValue(st.Node, f.Original, null);
            }
            catch (Exception e) { Plugin.L.LogWarning("Restore failed: " + e.Message); }
            var o = st.Node as Il2CppObjectBase;
            if (o != null) running.Remove(o.Pointer);
        }

        static PropertyInfo P(object node, string name)
        {
            Type t = node.GetType();
            Dictionary<string, PropertyInfo> d;
            if (!props.TryGetValue(t, out d)) props[t] = d = new Dictionary<string, PropertyInfo>();
            PropertyInfo p;
            if (!d.TryGetValue(name, out p))
                d[name] = p = t.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            return p;
        }

        static int Int(object node, string name)
        {
            var p = P(node, name);
            return p == null ? -1 : Convert.ToInt32(p.GetValue(node, null));
        }

        static bool Bool(object node, string name)
        {
            var p = P(node, name);
            return p != null && Convert.ToBoolean(p.GetValue(node, null));
        }

        static object Begin(object node, ActorInfo caster)
        {
            try
            {
                var o = node as Il2CppObjectBase;
                if (o == null || caster == null) return null;
                float f = Scale.Of(caster);
                if (Math.Abs(f - 1f) < 0.0001f) return null;
                if (!running.Add(o.Pointer)) return null;          // the same node is already running
                var st = new NodeState { Node = node, Fields = new List<Field>(4) };
                Plan(node, f, st);
                if (st.Fields.Count == 0)
                {
                    running.Remove(o.Pointer);
                    return null;
                }
                return st;
            }
            catch (Exception e)
            {
                Plugin.L.LogWarning("Node scaling failed: " + e.Message);
                return null;
            }
        }

        // multiply (or, with divide, divide) one float field for the duration of the call
        static void Mul(object node, NodeState st, string name, float factor)
        {
            var p = P(node, name);
            if (p == null) return;
            float cur = Convert.ToSingle(p.GetValue(node, null));
            if (cur == 0f) return;
            IntPtr ptr = ((Il2CppObjectBase)node).Pointer;
            string key = ptr.ToInt64().ToString("X") + ":" + name;
            float[] rec;
            // a value we wrote ourselves and never put back: start again from its original
            if (lastWritten.TryGetValue(key, out rec) && rec[1] == cur) cur = rec[0];
            float scaled = cur * factor;
            lastWritten[key] = new[] { cur, scaled };
            p.SetValue(node, scaled, null);
            st.Fields.Add(new Field { Prop = p, Original = cur, Written = scaled });
        }

        // "rate x stat": the stat is already inflated for the four inflated stats, otherwise the rate is
        static void Rate(object node, NodeState st, string rateName, string attributeName, float f)
        {
            if (!Scale.IsInflated(Int(node, attributeName))) Mul(node, st, rateName, f);
        }

        static void Plan(object node, float f, NodeState st)
        {
            if (node is SkillEffectDamageNode)
            {
                Mul(node, st, "fixedValue", f);
                if (!Bool(node, "scaleFromTriggerDamage")) Rate(node, st, "rate", "attribute", f);
            }
            else if (node is SkillEffectAttackBasedSanDamageNode)
            {
                Mul(node, st, "fixedValue", f);
            }
            else if (node is SkillEffectHealNode)
            {
                Mul(node, st, "fixedValue", f);
                int src = Int(node, "valueSourceType");          // ValueSourceType
                if (src == 1 || src == 5) Mul(node, st, "rate", f);               // primary attribute, buff layers
                else if (src == 2) Rate(node, st, "rate", "secondaryAttribute", f);
            }
            else if (node is SkillEffectHatredDamageNode)
            {
                Mul(node, st, "fixedValuePerHatred", f);
                Rate(node, st, "ratePerHatred", "attribute", f);
            }
            else if (node is SkillEffectPurgeAndDamageNode)
            {
                Mul(node, st, "fixedValue", f);
                Rate(node, st, "rate", "attribute", f);
            }
            else if (node is SkillEffectSanStealNode)
            {
                Mul(node, st, "fixedValue", f);
            }
            else if (node is SkillEffectFightBackNode)
            {
                Mul(node, st, "fixedDamage", f);
                Rate(node, st, "damageRate", "damageAttribute", f);
            }
            else if (node is SkillEffectModifyAttributeNode)
            {
                // changes current HP or SAN by "plain + percentage x stat (or x damage dealt)"
                Mul(node, st, "fixedValue", f);
                if (!Bool(node, "fromDamage")) Rate(node, st, "percentage", "sourceAttribute", f);
            }
            else if (node is SkillEffectAdjustShieldTypeValueNode)
            {
                int kind = Int(node, "adjustValueType");          // 1 new value, 2 delta, 3 percent
                if (kind == 1 || kind == 2) Mul(node, st, "value", f);
            }
            else if (node is ShiledNode)
            {
                Mul(node, st, "fixedValue", f);
                Rate(node, st, "rate", "attribute", f);
            }
            else if (node is ShieldWithCasterMaxHPNode)
            {
                Mul(node, st, "fixedValue", f);
                Mul(node, st, "fixedValueLv2", f);
                Mul(node, st, "fixedValueLv3", f);
            }
            else if (node is RecoveryBuffNode)
            {
                if (Int(node, "recoveryMode") == 0) Mul(node, st, "recoveryValue", f);   // Fixed
            }
            else if (node is BlackMistInfectionBuffNode)
            {
                Mul(node, st, "sanLossPerLayer", f);
            }
            else if (node is MarkerBuffNode || node is BuffLayerFromBuffNode)
            {
                // the buff's own amount (damage per turn of a poison and so on); ratios stay small
                var p = P(node, "fixedValue");
                if (p != null && Math.Abs(Convert.ToSingle(p.GetValue(node, null))) >= AbsoluteFrom)
                    Mul(node, st, "fixedValue", f);
            }
            else if (node is ProtectionBuffNode)
            {
                // "target stat + percentage x source stat": the result is inflated again when read
                if (Scale.IsInflated(Int(node, "sourceAttribute"))) Mul(node, st, "percentage", 1f / f);
            }
            else if (node is DamageModifierNode)
            {
                int type = Int(node, "modifierType");             // ModifierType: 0 flat
                int src = Int(node, "valueSourceType");
                bool inflatedSource = src == 2 && Scale.IsInflated(Int(node, "secondaryAttribute"));
                if (type == 0)
                {
                    Mul(node, st, "fixedValue", f);
                    if ((src == 1 || src == 2 || src == 5) && !inflatedSource) Mul(node, st, "rate", f);
                }
                else if (inflatedSource)
                {
                    Mul(node, st, "rate", 1f / f);                // a ratio built from an inflated stat
                }
            }
        }

        // A buff amount below this is taken for a ratio (0.2 = 20%), not for points of HP or SAN.
        const float AbsoluteFrom = 3f;
    }

    // Debug aid: lists every skill graph node with its numbers.
    internal static class SkillDump
    {
        static int frames;
        static bool done;

        public static void Install(Harmony h)
        {
            try
            {
                var t = typeof(UnityEngine.EventSystems.EventSystem);
                h.Patch(AccessTools.Method(t, "Update"), postfix: new HarmonyMethod(typeof(SkillDump).GetMethod("Tick", BindingFlags.Static | BindingFlags.Public)));
            }
            catch (Exception e) { Plugin.L.LogWarning("Dump hook failed: " + e.Message); }
        }

        public static void Tick()
        {
            if (done || ++frames < 180) return;
            done = true;
            try { Run(); }
            catch (Exception e) { Plugin.L.LogWarning("Skill dump failed: " + e); }
        }

        static void Run()
        {
            var sb = new StringBuilder();
            var asm = typeof(BaseNode).Assembly;
            var all = UnityEngine.Resources.LoadAll("", Il2CppInterop.Runtime.Il2CppType.Of<SkillNodeGraph>());
            int graphs = 0, nodes = 0;
            foreach (var obj in all)
            {
                var g = obj.TryCast<SkillNodeGraph>();
                if (g == null || g.nodes == null) continue;
                graphs++;
                for (int i = 0; i < g.nodes.Count; i++)
                {
                    var n = g.nodes[i];
                    if (n == null) continue;
                    string tn = n.GetIl2CppType().FullName;
                    Type mt = asm.GetType(tn);
                    if (mt == null) { sb.AppendLine(g.name + "\t" + tn + "\t?"); continue; }
                    object w = Activator.CreateInstance(mt, new object[] { n.Pointer });
                    var parts = new List<string>();
                    foreach (var p in mt.GetProperties(BindingFlags.Public | BindingFlags.Instance))
                    {
                        if (!p.CanRead || p.GetIndexParameters().Length != 0) continue;
                        Type pt = p.PropertyType;
                        if (!(pt == typeof(float) || pt == typeof(int) || pt == typeof(bool) || pt.IsEnum)) continue;
                        if (p.DeclaringType == null || p.DeclaringType.Assembly != asm) continue;
                        if (p.Name == "ID" || p.Name == "parent" || p.Name == "children") continue;
                        try
                        {
                            object v = p.GetValue(w, null);
                            parts.Add(p.Name + "=" + Convert.ToString(v, CultureInfo.InvariantCulture));
                        }
                        catch { }
                    }
                    nodes++;
                    sb.AppendLine(g.name + "\t" + tn + "\t" + string.Join(" ", parts));
                }
            }
            string path = Path.Combine(Paths.BepInExRootPath, "nonand2-inflation-skills.txt");
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
            Plugin.L.LogInfo("Skill dump: " + graphs + " graphs, " + nodes + " nodes -> " + path);
        }
    }
}
