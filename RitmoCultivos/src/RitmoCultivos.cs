using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace RitmoCultivos
{
    /// <summary>
    /// Hace que los cultivos crezcan como si el mes durase los días elegidos,
    /// sin cambiar la duración real del mes en el mundo.
    /// </summary>
    public class RitmoCultivosSystem : ModSystem
    {
        public const string ConfigKey = "cropGrowthDaysPerMonth";
        const string HarmonyId = "ritmocultivos";
        const string DefaultOption = "9";

        // Las mismas opciones que ofrece el juego para "Días por mes", más "auto" (sin cambios).
        static readonly string[] Options = { "auto", "30", "20", "12", "9", "6", "3" };

        // En un jugador, cliente y servidor comparten proceso: el parche se aplica una sola vez.
        static readonly object patchLock = new object();
        static int users;
        static Harmony harmony;

        // 0 = usar los días por mes del mundo
        static volatile int cropDays;

        bool registered;

        public override void Start(ICoreAPI api)
        {
            lock (patchLock)
            {
                registered = true;
                if (users++ > 0) return;

                harmony = new Harmony(HarmonyId);
                var transpiler = new HarmonyMethod(typeof(RitmoCultivosSystem), nameof(ReplaceDaysPerMonth));

                // Crecimiento real
                harmony.Patch(AccessTools.Method(typeof(BlockEntityFarmland), "GetHoursForNextStage"), transpiler: transpiler);
                // Tiempo de crecimiento que se muestra en las semillas
                harmony.Patch(AccessTools.Method(typeof(ItemPlantableSeed), "GetHeldItemInfo"), transpiler: transpiler);
            }
        }

        public override void StartServerSide(ICoreServerAPI api)
        {
            api.Event.SaveGameLoaded += () =>
            {
                LoadOption(api);
                Mod.Logger.Notification("Cultivos: {0} dias por mes (mundo: {1})",
                    cropDays == 0 ? "auto" : cropDays.ToString(), api.World.Calendar.DaysPerMonth);
            };

            api.ChatCommands.Create("cultivos")
                .WithAlias("cropspeed")
                .WithDescription(Lang.Get("ritmocultivos:cmd-desc"))
                .RequiresPrivilege(Privilege.controlserver)
                .WithArgs(api.ChatCommands.Parsers.OptionalWordRange("dias", Options))
                .HandleWith(args => OnCommand(api, args));
        }

        public override void StartClientSide(ICoreClientAPI api)
        {
            api.Event.LevelFinalize += () => LoadOption(api);
        }

        public override void Dispose()
        {
            lock (patchLock)
            {
                if (!registered) return;
                registered = false;
                if (--users > 0) return;

                harmony?.UnpatchAll(HarmonyId);
                harmony = null;
                cropDays = 0;
            }
        }

        static void LoadOption(ICoreAPI api)
        {
            cropDays = ToDays(api.World.Config.GetAsString(ConfigKey, DefaultOption));
        }

        static int ToDays(string option)
        {
            // Cualquier valor fuera de las opciones predeterminadas equivale a "auto"
            return Options.Contains(option) && int.TryParse(option, out int days) ? days : 0;
        }

        static TextCommandResult OnCommand(ICoreServerAPI api, TextCommandCallingArgs args)
        {
            string lang = args.LanguageCode;
            int worldDays = api.World.Calendar.DaysPerMonth;

            if (!args.Parsers[0].IsMissing)
            {
                string option = (string)args[0];
                api.World.Config.SetString(ConfigKey, option);
                cropDays = ToDays(option);
            }

            string text = cropDays == 0
                ? Lang.GetL(lang, "ritmocultivos:status-auto", worldDays)
                : Lang.GetL(lang, "ritmocultivos:status", cropDays, worldDays);

            return TextCommandResult.Success(text + "\n" + Lang.GetL(lang, "ritmocultivos:options", string.Join(", ", Options)));
        }

        public static int CropDaysPerMonth(IGameCalendar calendar)
        {
            int days = cropDays;
            return days > 0 ? days : calendar.DaysPerMonth;
        }

        static IEnumerable<CodeInstruction> ReplaceDaysPerMonth(IEnumerable<CodeInstruction> instructions)
        {
            var original = AccessTools.PropertyGetter(typeof(IGameCalendar), nameof(IGameCalendar.DaysPerMonth));
            var replacement = AccessTools.Method(typeof(RitmoCultivosSystem), nameof(CropDaysPerMonth));

            int count = 0;
            var result = new List<CodeInstruction>();
            foreach (var instruction in instructions)
            {
                if (instruction.Calls(original))
                {
                    instruction.opcode = System.Reflection.Emit.OpCodes.Call;
                    instruction.operand = replacement;
                    count++;
                }
                result.Add(instruction);
            }

            if (count == 0)
            {
                throw new InvalidOperationException("Ritmo de Cultivos no es compatible con esta version del juego: el calculo de crecimiento ha cambiado.");
            }
            return result;
        }
    }
}
