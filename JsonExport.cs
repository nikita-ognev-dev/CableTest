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
                { "specification", BuildSpecification(elements) },
                { "unconnectedConnectors", scan.Unconnected }
            };
        }

        private static Dictionary<string, object> ToJson(Element e)
        {
            FamilyInstance fi = e as FamilyInstance;
            string family = fi != null && fi.Symbol != null ? fi.Symbol.Family.Name : e.Name;
            ElementType elementType = e.Document.GetElement(e.GetTypeId()) as ElementType;
            string typeName = fi != null && fi.Symbol != null ? fi.Symbol.Name : (elementType == null ? "" : elementType.Name);
            string category = e.Category == null ? "" : e.Category.Name;
            bool light = e.Category != null && e.Category.Id.IntegerValue == (int)BuiltInCategory.OST_LightingFixtures;
            bool socket = family.IndexOf("Розетка", StringComparison.OrdinalIgnoreCase) >= 0;
            string role = e is MEPCurve ? "route" : category.IndexOf("Соединительные детали коробов", StringComparison.OrdinalIgnoreCase) >= 0 ? "fitting" : light || socket ? "load" : "device";
            var data = new Dictionary<string, object>
            {
                { "id", e.Id.IntegerValue.ToString() }, { "uniqueId", e.UniqueId }, { "category", category },
                { "family", family }, { "type", typeName }, { "role", role },
                { "mark", Param(e, "Марка") }, { "panel", Param(e, "Щит") },
                { "manufacturer", FirstParam(e, "Производитель", "Изготовитель") },
                { "article", Param(e, "Артикул") }, { "name", Param(e, "Наименование") },
                { "physicalAddressArea", Param(e, "область") }, { "physicalAddressLine", Param(e, "линия") }, { "physicalAddressDevice", Param(e, "устройство") },
                { "groupAddress1", Param(e, "Групповой адрес канала 1") }, { "groupAddress2", Param(e, "Групповой адрес канала 2") },
                { "groupAddress3", Param(e, "Групповой адрес канала 3") }, { "groupAddress4", Param(e, "Групповой адрес канала 4") },
                { "dpt1", Param(e, "DPT канала 1") }, { "dpt2", Param(e, "DPT канала 2") },
                { "dpt3", Param(e, "DPT канала 3") }, { "dpt4", Param(e, "DPT канала 4") },
                { "function1", Param(e, "Функция канала 1") }, { "function2", Param(e, "Функция канала 2") }
            };
            data["function3"] = Param(e, "Функция канала 3");
            data["function4"] = Param(e, "Функция канала 4");
            for (int channel = 1; channel <= 4; channel++)
                data["targetId" + channel] = Param(e, "ID цели канала " + channel);
            if (role == "route")
            {
                double? lengthMeters = GetLengthMeters(e);
                data["length"] = lengthMeters.HasValue ? (object)Math.Round(lengthMeters.Value, 3) : null;
                data["lengthUnit"] = "м";
                data["lengthDetermination"] = lengthMeters.HasValue
                    ? "Геометрическая длина элемента MEPCurve, переведённая из внутренних единиц Revit"
                    : "Не удалось определить: у элемента нет LocationCurve";
            }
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

        private static double? GetLengthMeters(Element element)
        {
            LocationCurve location = element.Location as LocationCurve;
            if (location == null || location.Curve == null) return null;
            return UnitUtils.ConvertFromInternalUnits(location.Curve.Length, UnitTypeId.Meters);
        }

        private static List<Dictionary<string, object>> BuildSpecification(List<Dictionary<string, object>> elements)
        {
            return elements
                .Where(e => (string)e["role"] != "route")
                .GroupBy(e => String.Join("|", (string)e["role"], (string)e["family"], (string)e["type"], (string)e["article"], (string)e["manufacturer"]))
                .Select(group =>
                {
                    Dictionary<string, object> first = group.First();
                    return new Dictionary<string, object>
                    {
                        { "role", first["role"] }, { "family", first["family"] }, { "type", first["type"] },
                        { "article", first["article"] }, { "manufacturer", first["manufacturer"] },
                        { "quantity", group.Count() }, { "unit", "шт" },
                        { "quantityDetermination", "Количество экземпляров в модели" }
                    };
                })
                .Concat(elements.Where(e => (string)e["role"] == "route")
                    .GroupBy(e => String.Join("|", (string)e["family"], (string)e["type"], (string)e["article"], (string)e["manufacturer"]))
                    .Select(group =>
                    {
                        Dictionary<string, object> first = group.First();
                        double total = group.Where(e => e["length"] != null).Sum(e => Convert.ToDouble(e["length"], System.Globalization.CultureInfo.InvariantCulture));
                        return new Dictionary<string, object>
                        {
                            { "role", "route" }, { "family", first["family"] }, { "type", first["type"] },
                            { "article", first["article"] }, { "manufacturer", first["manufacturer"] },
                            { "quantity", Math.Round(total, 3) }, { "unit", "м" },
                            { "quantityDetermination", "Сумма геометрических длин участков трассы в модели" },
                            { "segmentCount", group.Count() }
                        };
                    }))
                .ToList();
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
            AddChannels(result, gira, lights, "выход Gira управляет светильником", true);
            AddChannels(result, input, switches, "вход ITR102 связан с выключателем", false);
            AddMany(result, psu, elements.Where(e => e == gira || e == input).ToList(), "питает шину KNX");
            return result;
        }

        private static void AddMany(List<Dictionary<string, object>> list, Element source, IEnumerable<Element> targets, string relation)
        { if (source != null) foreach (Element target in targets) AddLink(list, source, target, relation, null); }

        private static void AddChannels(List<Dictionary<string, object>> list, Element source, List<Element> targets, string relation, bool useTargets)
        {
            if (source == null) return;
            bool hasExplicitTargets = useTargets && Enumerable.Range(1, 4)
                .Any(channel => !String.IsNullOrWhiteSpace(Param(source, "ID цели канала " + channel)));
            if (hasExplicitTargets)
            {
                for (int channel = 1; channel <= 4; channel++)
                {
                    string targetId = Param(source, "ID цели канала " + channel);
                    if (String.IsNullOrWhiteSpace(targetId)) continue;
                    Element target = targets.FirstOrDefault(e =>
                        String.Equals(e.Id.IntegerValue.ToString(), targetId.Trim(), StringComparison.OrdinalIgnoreCase)
                        || String.Equals(e.UniqueId, targetId.Trim(), StringComparison.OrdinalIgnoreCase));
                    if (target != null) AddLink(list, source, target, relation, channel.ToString());
                }
                return;
            }

            // Совместимость со старыми моделями: пока в семействе не заполнены ID целей,
            // первые две нагрузки сопоставляются первым двум каналам.
            for (int i = 0; i < targets.Count && i < 2; i++)
                AddLink(list, source, targets[i], relation, (i + 1).ToString());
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
