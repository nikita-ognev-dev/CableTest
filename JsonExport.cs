using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using System;
using System.Collections.Generic;
using System.Linq;

namespace RevitConnectionDiagnostic
{
    internal static class JsonExport
    {
        public static object Build(Element panel, string panelMark, List<Element> assigned, ConnectionScanResult scan, List<string> warnings)
        {
            List<Dictionary<string, object>> elements = scan.Visited.Select(ToJson).ToList();
            return new Dictionary<string, object>
            {
                { "panel", ToJson(panel) }, { "panelMark", panelMark },
                { "elementsAssignedToPanel", assigned.Select(ToJson).ToList() },
                { "elementsInPhysicalNetwork", elements }, { "connections", scan.Connections },
                { "logicalConnections", BuildLogicalConnections(scan.Visited) }, { "warnings", warnings },
                { "loads", elements.Where(e => (string)e["role"] == "load").ToList() },
                { "cableSegments", elements.Where(e => (string)e["role"] == "route" || (string)e["role"] == "fitting").ToList() },
                { "unconnectedConnectors", scan.Unconnected }
            };
        }

        private static Dictionary<string, object> ToJson(Element e)
        {
            FamilyInstance fi = e as FamilyInstance;
            string family = fi != null && fi.Symbol != null ? fi.Symbol.Family.Name : e.Name;
            string category = e.Category == null ? "" : e.Category.Name;
            bool light = e.Category != null && e.Category.Id.IntegerValue == (int)BuiltInCategory.OST_LightingFixtures;
            bool socket = family.IndexOf("Розетка", StringComparison.OrdinalIgnoreCase) >= 0;
            string role = e is MEPCurve ? "route" : category.IndexOf("Соединительные детали коробов", StringComparison.OrdinalIgnoreCase) >= 0 ? "fitting" : light || socket ? "load" : "device";
            var data = new Dictionary<string, object>
            {
                { "id", e.Id.IntegerValue.ToString() }, { "uniqueId", e.UniqueId }, { "category", category },
                { "family", family }, { "type", fi != null && fi.Symbol != null ? fi.Symbol.Name : "" }, { "role", role },
                { "mark", Param(e, "Марка") }, { "panel", Param(e, "Щит") },
                { "manufacturer", FirstParam(e, "Производитель", "Изготовитель") },
                { "article", Param(e, "Артикул") }, { "name", Param(e, "Наименование") },
                { "physicalAddressArea", Param(e, "область") }, { "physicalAddressLine", Param(e, "линия") }, { "physicalAddressDevice", Param(e, "устройство") },
                { "groupAddress1", Param(e, "Групповой адрес канала 1") }, { "groupAddress2", Param(e, "Групповой адрес канала 2") },
                { "dpt1", Param(e, "DPT канала 1") }, { "dpt2", Param(e, "DPT канала 2") },
                { "function1", Param(e, "Функция канала 1") }, { "function2", Param(e, "Функция канала 2") }
            };
            if (role == "load" && fi != null)
            {
                try
                {
                    Room room = fi.Room;
                    data["room"] = room == null ? null : new Dictionary<string, object>
                    { { "id", room.Id.IntegerValue.ToString() }, { "name", room.Name }, { "number", Param(room, "Номер") } };
                }
                catch { data["room"] = null; }
            }
            return data;
        }

        private static string FirstParam(Element e, params string[] names)
        {
            foreach (string name in names) { string v = Param(e, name); if (!String.IsNullOrWhiteSpace(v)) return v; }
            return "";
        }

        private static string Param(Element e, string name)
        {
            Parameter p = e.LookupParameter(name);
            if ((p == null || !p.HasValue) && e is FamilyInstance)
            { FamilySymbol symbol = ((FamilyInstance)e).Symbol; if (symbol != null) p = symbol.LookupParameter(name); }
            if (p == null || !p.HasValue) return "";
            if (p.StorageType == StorageType.String) return p.AsString() ?? "";
            if (p.StorageType == StorageType.Integer) return p.AsInteger().ToString();
            return p.AsValueString() ?? "";
        }

        private static List<Dictionary<string, object>> BuildLogicalConnections(List<Element> elements)
        {
            var result = new List<Dictionary<string, object>>();
            List<Element> lights = elements.Where(e => e.Category != null && e.Category.Id.IntegerValue == (int)BuiltInCategory.OST_LightingFixtures).OrderBy(e => e.Id.IntegerValue).ToList();
            List<Element> sockets = elements.Where(e => Family(e).IndexOf("Розетка", StringComparison.OrdinalIgnoreCase) >= 0).OrderBy(e => e.Id.IntegerValue).ToList();
            List<Element> switches = elements.Where(e => Family(e).IndexOf("IEK_Skandy", StringComparison.OrdinalIgnoreCase) >= 0 || Family(e).IndexOf("выключателя", StringComparison.OrdinalIgnoreCase) >= 0).OrderBy(e => e.Id.IntegerValue).ToList();
            Element protectLight = elements.FirstOrDefault(e => Family(e).IndexOf("Защита освещения", StringComparison.OrdinalIgnoreCase) >= 0);
            Element protectSocket = elements.FirstOrDefault(e => Family(e).IndexOf("Защита розеток", StringComparison.OrdinalIgnoreCase) >= 0);
            Element gira = elements.FirstOrDefault(e => Family(e).IndexOf("Gira_104500", StringComparison.OrdinalIgnoreCase) >= 0);
            Element input = elements.FirstOrDefault(e => Family(e).IndexOf("Модуль бинарных входов", StringComparison.OrdinalIgnoreCase) >= 0);
            Element psu = elements.FirstOrDefault(e => Family(e).IndexOf("Источник питания", StringComparison.OrdinalIgnoreCase) >= 0);
            AddMany(result, protectLight, lights, "защищает линию освещения");
            AddMany(result, protectSocket, sockets, "защищает линию розеток");
            AddChannels(result, gira, lights, "выход Gira управляет светильником");
            AddChannels(result, input, switches, "вход ITR102 связан с выключателем");
            AddMany(result, psu, elements.Where(e => e == gira || e == input).ToList(), "питает шину KNX");
            return result;
        }

        private static void AddMany(List<Dictionary<string, object>> list, Element source, IEnumerable<Element> targets, string relation)
        { if (source != null) foreach (Element target in targets) AddLink(list, source, target, relation, null); }

        private static void AddChannels(List<Dictionary<string, object>> list, Element source, List<Element> targets, string relation)
        {
            if (source == null) return;
            for (int i = 0; i < targets.Count && i < 2; i++) AddLink(list, source, targets[i], relation, (i + 1).ToString());
        }

        private static void AddLink(List<Dictionary<string, object>> list, Element source, Element target, string relation, string channel)
        {
            int n; Int32.TryParse(channel, out n);
            list.Add(new Dictionary<string, object>
            {
                { "fromId", source.Id.IntegerValue.ToString() }, { "toId", target.Id.IntegerValue.ToString() }, { "relation", relation }, { "channel", channel },
                { "groupAddress", channel == null ? "" : Param(source, "Групповой адрес канала " + n) },
                { "dpt", channel == null ? "" : Param(source, "DPT канала " + n) },
                { "function", channel == null ? "" : Param(source, "Функция канала " + n) }
            });
        }

        private static string Family(Element e)
        { FamilyInstance fi = e as FamilyInstance; return fi != null && fi.Symbol != null ? fi.Symbol.Family.Name : e.Name; }
    }
}
