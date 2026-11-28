using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using System.Collections.Generic;
using System.Linq;

namespace RevitConnectionDiagnostic
{
    internal sealed class ConnectionScanResult
    {
        public List<Element> Visited = new List<Element>();
        public List<Dictionary<string, object>> Connections = new List<Dictionary<string, object>>();
        public List<string> Unconnected = new List<string>();
    }

    internal static class PhysicalConnectionScanner
    {
        public static ConnectionScanResult Scan(IEnumerable<Element> starts)
        {
            var result = new ConnectionScanResult();
            var queue = new Queue<Element>();
            var visited = new HashSet<ElementId>();
            var edgeKeys = new HashSet<string>();
            foreach (Element e in starts) if (visited.Add(e.Id)) queue.Enqueue(e);

            while (queue.Count > 0)
            {
                Element current = queue.Dequeue();
                result.Visited.Add(current);
                ConnectorManager manager = GetConnectorManager(current);
                if (manager == null) continue;
                int connectorIndex = 0;
                foreach (Connector connector in manager.Connectors)
                {
                    connectorIndex++;
                    bool connected;
                    try { connected = connector.IsConnected; }
                    catch { continue; }
                    if (!connected)
                    {
                        result.Unconnected.Add(Describe(current) + ", коннектор " + connectorIndex + " — НЕ ПОДКЛЮЧЁН");
                        continue;
                    }
                    int refs = 0;
                    foreach (Connector reference in connector.AllRefs)
                    {
                        Element owner = reference.Owner;
                        if (owner == null || owner.Id == current.Id || !IsPhysical(reference)) continue;
                        refs++;
                        string key = current.Id.IntegerValue + ":" + owner.Id.IntegerValue;
                        string reverse = owner.Id.IntegerValue + ":" + current.Id.IntegerValue;
                        if (edgeKeys.Add(key) && edgeKeys.Add(reverse))
                            result.Connections.Add(new Dictionary<string, object> {
                                { "fromId", current.Id.IntegerValue.ToString() }, { "toId", owner.Id.IntegerValue.ToString() },
                                { "from", Describe(current) }, { "to", Describe(owner) }
                            });
                        if (visited.Add(owner.Id)) queue.Enqueue(owner);
                    }
                    if (refs == 0) result.Unconnected.Add(Describe(current) + ", коннектор " + connectorIndex + " — физическая связь не найдена");
                }
            }
            return result;
        }

        private static ConnectorManager GetConnectorManager(Element element)
        {
            try
            {
                Conduit conduit = element as Conduit;
                if (conduit != null) return conduit.ConnectorManager;
                MEPCurve curve = element as MEPCurve;
                if (curve != null) return curve.ConnectorManager;
                FamilyInstance fi = element as FamilyInstance;
                if (fi != null && fi.MEPModel != null) return fi.MEPModel.ConnectorManager;
            }
            catch { }
            return null;
        }

        private static bool IsPhysical(Connector c)
        {
            return c.ConnectorType == ConnectorType.End || c.ConnectorType == ConnectorType.Curve || c.ConnectorType == ConnectorType.Physical;
        }

        public static string Describe(Element e)
        {
            string category = e.Category == null ? "без категории" : e.Category.Name;
            FamilyInstance fi = e as FamilyInstance;
            string name = fi != null && fi.Symbol != null ? fi.Symbol.Family.Name + " : " + fi.Symbol.Name : e.Name;
            return "[Id " + e.Id.IntegerValue + "] " + category + " — " + name;
        }
    }
}
