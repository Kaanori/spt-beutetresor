using BepInEx.Unity.IL2CPP;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using Comfort.Common;
using EFT;
using EFT.Communications;
using EFT.InventoryLogic;
using EFT.UI;
using HarmonyLib;
using SPTushonka.Reflection.Patching;
using UnityEngine;

namespace Beutetresor
{
	// During the raid, automatically moves dog tags and keys from
	// backpack, vest and pockets into the secure container.
	[BepInPlugin("com.kaan.beutetresor", "Beutetresor", "2.0.0")]
	[BepInDependency("com.sptushonka.core")]
	public class MainPlugin : BasePlugin
	{
		private const EquipmentSlot SlotRucksack = (EquipmentSlot)4;
		private const EquipmentSlot SlotSicherheitsbehaelter = (EquipmentSlot)5;
		private const EquipmentSlot SlotWeste = (EquipmentSlot)6;
		private const EquipmentSlot SlotTaschen = (EquipmentSlot)8;

		internal static ConfigEntry<bool> Eingeschaltet;
		internal static ConfigEntry<bool> NimmErkennungsmarken;
		internal static ConfigEntry<bool> NimmSchluessel;
		internal static ConfigEntry<bool> NimmGeld;
		internal static ConfigEntry<bool> AusRucksack;
		internal static ConfigEntry<bool> AusWeste;
		internal static ConfigEntry<bool> AusTaschen;
		internal static ConfigEntry<float> Pruefabstand;
		internal static ConfigEntry<bool> MeldungAnzeigen;
		internal static ConfigEntry<bool> Protokoll;
		internal static ConfigEntry<bool> InFaecherEinsortieren;
		internal static ConfigEntry<bool> RucksackEtuisNutzen;
		internal static ConfigEntry<bool> TresorNachsortieren;

		private float _naechstePruefung;

		// While an inventory or loot window is open, nothing is moved.
		// Reason: a move while a window is open changes the grids under the
		// live display - the UI then shows stale or duplicate contents.
		//
		// Don't rely on Close() alone: if the screen is switched away by
		// another route (looting a body, death, extract), Close() doesn't arrive
		// and in 1.2.0 the lock stayed stuck for the rest of the raid -
		// then nothing was sorted at all any more. So we remember the
		// window and check on every tick whether it is really still visible.
		private static bool _fensterOffen;
		private static MonoBehaviour _offenesFenster;
		private static float _naechstePruefungStatisch;

		internal static void FensterGeoeffnet(MonoBehaviour fenster)
		{
			_fensterOffen = true;
			_offenesFenster = fenster;
		}

		internal static void FensterGeschlossen()
		{
			_fensterOffen = false;
			_offenesFenster = null;
			_naechstePruefungStatisch = 0f;   // tidy up once right after closing
		}

		private static bool FensterWirklichOffen()
		{
			if (!_fensterOffen)
			{
				return false;
			}
			if (_offenesFenster == null || !_offenesFenster.gameObject.activeInHierarchy)
			{
				FensterGeschlossen();
				return false;
			}
			return true;
		}

		private static MainPlugin _selbst;

		public override void Load()
		{
			_selbst = this;
			Eingeschaltet = Config.Bind("1. General", "Enabled", true,
				"Automatically moves loot into the secure container during the raid.");
			InFaecherEinsortieren = Config.Bind("1. General", "Sort into cases in the container", true,
				"Puts every find into the matching case INSIDE the secure container - keys into\n"
				+ "the key tool, dogtags into the dogtag case - instead of loose in the grid.\n"
				+ "Which case fits is decided by its own filters; compartments\n"
				+ "without filters come last, so a large pouch does not\n"
				+ "grab everything. If nothing fits, the find goes into the container as before.\n"
				+ "Containers inside containers are searched too.");
			RucksackEtuisNutzen = Config.Bind("1. General", "Use cases in the backpack", true,
				"If there is no matching case in the secure container (or it is full), the find goes\n"
				+ "into a matching case in the backpack - a dogtag case, for example. Only if\n"
				+ "nothing fits there either does it end up loose in the secure container.");
			TresorNachsortieren = Config.Bind("1. General", "Tidy up the secure container", true,
				"Move dogtags, keys and money lying loose in the secure container or in a pouch\n"
				+ "inside it into the matching case in the container.");
			NimmErkennungsmarken = Config.Bind("2. What", "Dogtags", true,
				"Put dogtags of killed enemies into the secure container.");
			NimmSchluessel = Config.Bind("2. What", "Keys", true,
				"Put keys and keycards into the secure container.");
			NimmGeld = Config.Bind("2. What", "Money", true,
				"Put roubles, dollars, euros and GP coins into the secure container.\n"
				+ "If there is a wallet inside, its filters make the money go\n"
				+ "in there by itself.");
			AusRucksack = Config.Bind("3. Sources", "Backpack", true, "Also take from the backpack.");
			AusWeste = Config.Bind("3. Sources", "Rig", true, "Also take from the rig.");
			AusTaschen = Config.Bind("3. Sources", "Pockets", true, "Also take from the pockets.");
			Pruefabstand = Config.Bind("4. Timing", "Check interval (seconds)", 1f,
				new ConfigDescription("How often to check. Smaller means faster but costs a little performance.",
					new AcceptableValueRange<float>(0.25f, 10f), Array.Empty<object>()));
			MeldungAnzeigen = Config.Bind("5. Display", "In-game message", true,
				"Briefly shows what was moved into the secure container.");
			Protokoll = Config.Bind("5. Display", "Write log", false,
				"Writes every move to the BepInEx log file.");
			SettingsMigration.Run(Config, Log,
				("1. Allgemein", "Eingeschaltet", Eingeschaltet),
				("1. Allgemein", "In Faecher im Tresor einsortieren", InFaecherEinsortieren),
				("1. Allgemein", "Etuis im Rucksack nutzen", RucksackEtuisNutzen),
				("1. Allgemein", "Im Tresor nachsortieren", TresorNachsortieren),
				("2. Was", "Erkennungsmarken", NimmErkennungsmarken),
				("2. Was", "Schluessel", NimmSchluessel),
				("2. Was", "Geld", NimmGeld),
				("3. Woher", "Rucksack", AusRucksack),
				("3. Woher", "Weste", AusWeste),
				("3. Woher", "Taschen", AusTaschen),
				("4. Takt", "Pruefabstand (Sekunden)", Pruefabstand),
				("5. Anzeige", "Meldung im Spiel", MeldungAnzeigen),
				("5. Anzeige", "Ins Protokoll schreiben", Protokoll));
			FensterwaechterSetzen();
			// BasePlugin gets no Unity messages; a small component drives Update().
			AddComponent<Treiber>();
			Log.LogInfo("[Beutetresor] Active.");
		}

		// Hooks into opening and closing of the inventory screen.
		private void FensterwaechterSetzen()
		{
			try
			{
				new ZeigenPatch().Enable();
				new SchliessenPatch().Enable();
				Log.LogInfo("[Beutetresor] Window watcher active.");
			}
			catch (Exception ex)
			{
				Log.LogError("[Beutetresor] Window watcher failed: " + ex);
			}
		}

		private class ZeigenPatch : ModulePatch
		{
			protected override MethodBase GetTargetMethod()
			{
				// The overload with the loot item, as in 4.1.
				return AccessTools.Method(typeof(InventoryScreen), nameof(InventoryScreen.Show), new[]
				{
					typeof(EFT.HealthSystem.IHealthController), typeof(InventoryController),
					typeof(EFT.Quests.QuestController), typeof(EFT.Achievements.AchievementsController),
					typeof(EFT.Prestige.PrestigeController), typeof(CompoundItem), typeof(EInventoryTab),
					typeof(IEftSession), typeof(ItemContext), typeof(bool)
				});
			}

			[PatchPostfix]
			private static void Danach(InventoryScreen __instance)
			{
				FensterGeoeffnet(__instance);
			}
		}

		private class SchliessenPatch : ModulePatch
		{
			protected override MethodBase GetTargetMethod()
			{
				return AccessTools.Method(typeof(InventoryScreen), nameof(InventoryScreen.Close));
			}

			[PatchPrefix]
			private static void Vorher()
			{
				FensterGeschlossen();
			}
		}

		private class Treiber : MonoBehaviour
		{
			public Treiber(IntPtr pointer) : base(pointer) { }

			private void Update()
			{
				_selbst?.Takt();
			}
		}

		private void Takt()
		{
			if (!Eingeschaltet.Value || FensterWirklichOffen())
			{
				return;
			}
			if (_naechstePruefungStatisch == 0f)
			{
				_naechstePruefung = 0f;          // Window was just closed
				_naechstePruefungStatisch = -1f;
			}
			if (Time.time < _naechstePruefung)
			{
				return;
			}
			_naechstePruefung = Time.time + Pruefabstand.Value;
			try
			{
				Aufraeumen();
			}
			catch (Exception ex)
			{
				Log.LogError("[Beutetresor] Error while moving: " + ex);
			}
		}

		// Gets the player's inventory controller.
		private static InventoryController SteuererHolen(Player spieler)
		{
			if (spieler == null)
			{
				return null;
			}
			try
			{
				return spieler.InventoryController;
			}
			catch
			{
			}
			return null;
		}

		private static bool Passt(Item gegenstand)
		{
			if (gegenstand == null)
			{
				return false;
			}
			if (NimmErkennungsmarken.Value && gegenstand.GetItemComponent<DogtagComponent>() != null)
			{
				return true;
			}
			if (NimmSchluessel.Value && gegenstand.GetItemComponent<KeyComponent>() != null)
			{
				return true;
			}
			// Money has no component of its own - the game answers the
			// question via the template ID. CurrencyUtil also knows
			// the alternative IDs (such as the big rouble stack), so
			// don't maintain a list of IDs yourself.
			if (NimmGeld.Value && IstGeld(gegenstand))
			{
				return true;
			}
			return false;
		}

		private static bool IstGeld(Item gegenstand)
		{
			try
			{
				return CurrencyUtil.IsCurrencyId(gegenstand.TemplateId);
			}
			catch
			{
				return false;
			}
		}

		// Walks an item including its contents. Via CompoundItem, not via
		// the obfuscated base class name.
		private static IEnumerable<Item> AlleGegenstaende(Item wurzel)
		{
			if (wurzel == null)
			{
				yield break;
			}
			yield return wurzel;
			CompoundItem halter = wurzel as CompoundItem;
			if (halter == null)
			{
				yield break;
			}
			foreach (EFT.InventoryLogic.IContainer behaelter in halter.Containers)
			{
				foreach (Item kind in behaelter.Items)
				{
					if (kind == null || kind == wurzel)
					{
						continue;
					}
					foreach (Item enkel in AlleGegenstaende(kind))
					{
						yield return enkel;
					}
				}
			}
		}

		/// <summary>Looks for a slot for the item - first in the
		/// containers IN the vault (key tool, tag case, docs case), then in the
		/// vault itself.
		///
		/// WHY THIS ORDER: the vault accepts almost anything. Whoever asks
		/// it first always gets a yes - and the key ends up loose
		/// in the grid instead of in the key tool, although there is one. So ask the
		/// compartment containers first; if none says yes, the vault remains.
		///
		/// The filters do the work: a key tool only takes
		/// keys, TryFindLocationForItem rejects everything else on its
		/// own. So we don't need to know WHAT a container is.</summary>
		///
		/// 1.3.0: order of targets
		///   1. cases in the vault (with filters, also a case in a pouch in the vault)
		///   2. cases in the backpack
		///   3. pouches without filters in the vault
		///   4. the vault itself
		/// If the find is already in the vault, only cases in the vault qualify -
		/// nothing moves from the secure vault back into the backpack.</summary>
		///
		/// 1.4.0: keys first into the KM Case (Keymaster), if one is in the
		/// vault. The Quest Case (Aufgaben-Gepaeck) is never a target -
		/// it is in none of the lists (FaecherSammeln).
		private static ItemAddress FreienPlatzSuchen(Ziele ziele, Item gegenstand, bool schonImTresor)
		{
			CompoundItem jetzigerHalter = Halter(gegenstand);

			if (InFaecherEinsortieren.Value)
			{
				if (ziele.KmCase != null && ziele.KmCase != jetzigerHalter && IstSchluessel(gegenstand))
				{
					// Keymaster's limit for foreign keys (10 slots)
					// is checked by TryFindLocationForItem too - if it is full,
					// it continues with the old order.
					ItemAddress km = ImGitterSuchen(ziele.KmCase, gegenstand);
					if (km != null)
					{
						return km;
					}
				}
				ItemAddress a = InFaechernSuchen(ziele.EtuisTresor, gegenstand, jetzigerHalter);
				if (a != null || schonImTresor)
				{
					return a;
				}
				if (RucksackEtuisNutzen.Value)
				{
					a = InFaechernSuchen(ziele.EtuisRucksack, gegenstand, jetzigerHalter);
					if (a != null)
					{
						return a;
					}
				}
				a = InFaechernSuchen(ziele.BeutelTresor, gegenstand, jetzigerHalter);
				if (a != null)
				{
					return a;
				}
			}
			else if (schonImTresor)
			{
				return null;
			}

			return ImGitterSuchen(ziele.Tresor, gegenstand);
		}

		private static ItemAddress InFaechernSuchen(List<CompoundItem> faecher, Item gegenstand, CompoundItem jetzigerHalter)
		{
			for (int i = 0; i < faecher.Count; i++)
			{
				// Don't "move" into the container it is already in,
				// and not into itself.
				if (faecher[i] == jetzigerHalter || faecher[i] == gegenstand)
				{
					continue;
				}
				ItemAddress a = ImGitterSuchen(faecher[i], gegenstand);
				if (a != null)
				{
					return a;
				}
			}
			return null;
		}

		// The container the item is currently in (or null).
		private static CompoundItem Halter(Item gegenstand)
		{
			try
			{
				ItemAddress adresse = gegenstand.CurrentAddress;
				if (adresse == null || adresse.Container == null)
				{
					return null;
				}
				return adresse.Container.ParentItem as CompoundItem;
			}
			catch
			{
				return null;
			}
		}

		/// <summary>Quest Case from Aufgaben-Gepaeck - the
		/// Beutetresor never puts anything in there.</summary>
		internal const string QuestCaseId = "61afb620726b3782be0c8801";

		/// <summary>KM Case from Keymaster - first target for keys.</summary>
		internal const string KmCaseId = "6707ed1c4b4d4b6d00000001";

		private static bool IstSchluessel(Item gegenstand)
		{
			return gegenstand != null && gegenstand.GetItemComponent<KeyComponent>() != null;
		}

		private sealed class Ziele
		{
			public CompoundItem Tresor;
			public CompoundItem KmCase;
			public List<CompoundItem> EtuisTresor = new List<CompoundItem>();
			public List<CompoundItem> BeutelTresor = new List<CompoundItem>();
			public List<CompoundItem> EtuisRucksack = new List<CompoundItem>();
			public HashSet<CompoundItem> AlleEtuis = new HashSet<CompoundItem>();
		}

		private static ItemAddress ImGitterSuchen(CompoundItem ziel, Item gegenstand)
		{
			if (ziel == null || ziel.Grids == null)
			{
				return null;
			}
			ItemAddress adresse = default(ItemAddress);
			EFT.InventoryLogic.Grid[] gitter = ziel.Grids;
			for (int i = 0; i < gitter.Length; i++)
			{
				if (gitter[i].TryFindLocationForItem(gegenstand, out adresse) && adresse != null)
				{
					return adresse;
				}
			}
			return null;
		}

		/// <summary>Collects all containers below <paramref name="wurzel"/>,
		/// including nested ones (case in a pouch in the vault), split into
		/// "with filters" (cases) and "without filters" (pouches).
		///
		/// PRIORITY: a grid with filters is meant for something specific
		/// and goes first; at equal rank the smaller grid wins. That way
		/// a key ends up in the key tool and not in a big
		/// pouch that happens to be in the vault too.</summary>
		private static void FaecherSammeln(CompoundItem wurzel, List<CompoundItem> etuis, List<CompoundItem> beutel)
		{
			if (wurzel == null || wurzel.Grids == null)
			{
				return;
			}
			EFT.InventoryLogic.Grid[] gitter = wurzel.Grids;
			for (int i = 0; i < gitter.Length; i++)
			{
				foreach (Item drin in gitter[i].Items)
				{
					CompoundItem fach = drin as CompoundItem;
					if (fach == null || fach.Grids == null || fach.Grids.Length == 0
						|| fach.StringTemplateId == QuestCaseId)
					{
						continue;
					}
					if (FachRang(fach) < 100000)
					{
						etuis.Add(fach);
					}
					else if (beutel != null)
					{
						beutel.Add(fach);
					}
					FaecherSammeln(fach, etuis, beutel);
				}
			}
		}

		private static void NachRangSortieren(List<CompoundItem> faecher)
		{
			faecher.Sort(delegate (CompoundItem a, CompoundItem b)
			{
				return FachRang(a).CompareTo(FachRang(b));
			});
		}

		private static Ziele ZieleSammeln(CompoundItem tresor, CompoundItem rucksack)
		{
			Ziele z = new Ziele();
			z.Tresor = tresor;
			FaecherSammeln(tresor, z.EtuisTresor, z.BeutelTresor);
			// In the backpack only cases - pouches in the backpack are not storage
			// but a source themselves.
			FaecherSammeln(rucksack, z.EtuisRucksack, null);
			NachRangSortieren(z.EtuisTresor);
			NachRangSortieren(z.BeutelTresor);
			NachRangSortieren(z.EtuisRucksack);
			foreach (CompoundItem e in z.EtuisTresor) z.AlleEtuis.Add(e);
			z.KmCase = z.EtuisTresor.FirstOrDefault(e => e.StringTemplateId == KmCaseId);
			foreach (CompoundItem e in z.EtuisRucksack) z.AlleEtuis.Add(e);
			return z;
		}

		private static int FachRang(CompoundItem fach)
		{
			int flaeche = 0;
			bool mitFiltern = false;
			EFT.InventoryLogic.Grid[] gitter = fach.Grids;
			for (int i = 0; i < gitter.Length; i++)
			{
				flaeche += gitter[i].GridWidth * gitter[i].GridHeight;
				if (gitter[i].Filters != null && gitter[i].Filters.Length > 0)
				{
					mitFiltern = true;
				}
			}
			// Without a filter means "takes anything" - put such containers at the very
			// back so they don't snatch things away.
			return (mitFiltern ? 0 : 100000) + flaeche;
		}

		// With logging enabled, says WHERE the moving bails out.
		// Throttled: each message at most every 5 seconds, otherwise the
		// 1-second tick floods the log.
		private static readonly Dictionary<string, float> _letzteMeldung = new Dictionary<string, float>();

		private void Diagnose(string text)
		{
			if (!Protokoll.Value)
			{
				return;
			}
			float jetzt = Time.time;
			float vorher;
			if (_letzteMeldung.TryGetValue(text, out vorher) && jetzt - vorher < 5f)
			{
				return;
			}
			_letzteMeldung[text] = jetzt;
			Log.LogInfo("[Beutetresor] " + text);
		}

		private void Aufraeumen()
		{
			GameWorld welt = Singleton<GameWorld>.Instance;
			// There is a GameWorld in the hideout too (HideoutGameWorld) - and
			// after leaving the hideout it stays around until the next
			// raid start (TarkovApplication.HideHideout does not release
			// it). Its MainPlayer is the HideoutPlayer figure with the real
			// profile inventory controller. Without this check the mod
			// would also move things around in the hideout and in the main menu.
			if (welt == null || welt.TryCast<HideoutGameWorld>() != null)
			{
				return;   // no raid - normal, don't report
			}
			Player spieler = welt.MainPlayer;
			if (spieler == null)
			{
				Diagnose("Aborted: no player.");
				return;
			}
			InventoryController steuerung = SteuererHolen(spieler);
			if (steuerung == null || steuerung.Inventory == null)
			{
				Diagnose("Aborted: inventory controller not found.");
				return;
			}
			InventoryEquipment ausruestung = steuerung.Inventory.Equipment;
			if (ausruestung == null)
			{
				Diagnose("Aborted: no equipment.");
				return;
			}
			Slot tresorSlot = ausruestung.GetSlot(SlotSicherheitsbehaelter);
			CompoundItem tresor = (tresorSlot != null) ? (tresorSlot.ContainedItem as CompoundItem) : null;
			if (tresor == null)
			{
				Diagnose("Aborted: no secure container in the slot.");
				return;
			}

			List<EquipmentSlot> quellen = new List<EquipmentSlot>();
			if (AusRucksack.Value) quellen.Add(SlotRucksack);
			if (AusWeste.Value) quellen.Add(SlotWeste);
			if (AusTaschen.Value) quellen.Add(SlotTaschen);

			Slot rucksackSlot = ausruestung.GetSlot(SlotRucksack);
			CompoundItem rucksack = (rucksackSlot != null) ? (rucksackSlot.ContainedItem as CompoundItem) : null;
			Ziele ziele = ZieleSammeln(tresor, RucksackEtuisNutzen.Value ? rucksack : null);

			// Collect finds. What already sits in a case (in the vault or
			// in the backpack) is sorted and stays put - otherwise it would
			// be shoved back and forth between backpack case and vault.
			List<Item> kandidaten = new List<Item>();
			HashSet<Item> imTresor = new HashSet<Item>();
			foreach (EquipmentSlot slot in quellen)
			{
				Slot s = ausruestung.GetSlot(slot);
				KandidatenSammeln((s != null) ? s.ContainedItem : null, ziele, kandidaten);
			}
			if (TresorNachsortieren.Value && InFaecherEinsortieren.Value && ziele.EtuisTresor.Count > 0)
			{
				int vorher = kandidaten.Count;
				KandidatenSammeln(tresor, ziele, kandidaten);
				for (int i = vorher; i < kandidaten.Count; i++)
				{
					imTresor.Add(kandidaten[i]);
				}
			}
			if (kandidaten.Count == 0)
			{
				Diagnose("Nothing to do: no dogtags/keys/money outside the cases.");
				return;
			}
			Diagnose(kandidaten.Count + " item(s) found; cases in the secure container: " + ziele.EtuisTresor.Count
				+ ", pouches in the secure container: " + ziele.BeutelTresor.Count + ", cases in the backpack: " + ziele.EtuisRucksack.Count + ".");

			List<string> verschoben = new List<string>();
			foreach (Item gegenstand in kandidaten)
			{
				bool schonImTresor = imTresor.Contains(gegenstand);
				ItemAddress adresse = FreienPlatzSuchen(ziele, gegenstand, schonImTresor);
				if (adresse == null)
				{
					if (!schonImTresor)
					{
						Diagnose("No room in the secure container for " + Anzeigename(gegenstand) + ".");
					}
					continue;
				}
				var zug = EFT.InventoryLogic.ItemManipulator.Move(gegenstand, adresse, (EFT.InventoryLogic.ItemController)(object)steuerung, true);
				if (!zug.Succeeded)
				{
					Diagnose("Move rejected for " + Anzeigename(gegenstand) + " (Move not successful).");
					continue;
				}
				EFT.InventoryLogic.IOperationResult vorgang = (EFT.InventoryLogic.IOperationResult)(object)zug.Value;
				if (vorgang == null || !((EFT.InventoryLogic.ItemController)steuerung).CanExecute(vorgang))
				{
					Diagnose("CanExecute refused for " + Anzeigename(gegenstand) + ".");
					continue;
				}
				((EFT.InventoryLogic.ItemController)steuerung).RunNetworkTransaction(vorgang, null);
				verschoben.Add(Anzeigename(gegenstand));
				if (Protokoll.Value)
				{
					CompoundItem neu = adresse.Container != null ? adresse.Container.ParentItem as CompoundItem : null;
					Log.LogInfo("[Beutetresor] " + Anzeigename(gegenstand) + " -> " + (neu != null ? Anzeigename(neu) : "?"));
				}
			}

			if (verschoben.Count > 0 && MeldungAnzeigen.Value)
			{
				EFT.Communications.NotificationManager.DisplayMessageNotification(
					"Beutetresor: " + string.Join(", ", verschoben.ToArray()),
					(ENotificationDurationType)1, (ENotificationIconType)5, null);
			}
		}

		private static void KandidatenSammeln(Item wurzel, Ziele ziele, List<Item> kandidaten)
		{
			if (wurzel == null)
			{
				return;
			}
			foreach (Item g in AlleGegenstaende(wurzel))
			{
				if (g == wurzel || !Passt(g))
				{
					continue;
				}
				CompoundItem halter = Halter(g);
				if (halter != null && ziele.AlleEtuis.Contains(halter))
				{
					continue;
				}
				// Whatever was put into the Quest Case stays there -
				// only keys don't belong in it and move on.
				if (halter != null && halter.StringTemplateId == QuestCaseId && !IstSchluessel(g))
				{
					continue;
				}
				kandidaten.Add(g);
			}
		}

		private static string Anzeigename(Item gegenstand)
		{
			if (gegenstand == null)
			{
				return "?";
			}
			try
			{
				string text = gegenstand.LocalizedName();
				if (!string.IsNullOrEmpty(text))
				{
					return text;
				}
			}
			catch
			{
			}
			return gegenstand.StringTemplateId;
		}
	}
}
