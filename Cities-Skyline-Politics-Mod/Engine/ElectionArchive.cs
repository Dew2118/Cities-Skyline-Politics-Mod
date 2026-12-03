// ============================================================================
// File: ElectionArchive.cs
// ============================================================================
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Linq;
using System.Threading; // Added for background thread offloading
using UnityEngine;

namespace PoliticsMod
{
    public static class ElectionArchive
    {
        private static string _cachedCityName;
        private static string _cachedInstanceId;
        private static readonly object _fileWriteLock = new object();
        private static int _writeQueuedFlag = 0;

        public static void RecordParliamentEvent(string label, bool writeImmediately = true)
        {
            var st = PoliticsState.Instance;
            var simulation = SimulationManager.instance;
            if (st == null || simulation == null || string.IsNullOrEmpty(label))
                return;

            var date = simulation.m_currentGameTime;
            if (st.ParliamentTimelineEvents == null)
                st.ParliamentTimelineEvents = new List<ParliamentTimelineEvent>();
            st.ParliamentTimelineEvents.Add(new ParliamentTimelineEvent
            {
                ParliamentNumber = st.History != null ? st.History.Count : 0,
                DayIndex = (int)(date.Ticks / TimeSpan.TicksPerDay),
                Year = date.Year,
                Month = date.Month,
                Day = date.Day,
                Label = label
            });

            if (writeImmediately)
                Write(st.History);
        }

        public static void RecordParliamentEventsBatch(IList<string> labels)
        {
            if (labels == null || labels.Count == 0) return;
            var st = PoliticsState.Instance;
            if (st == null) return;

            for (int i = 0; i < labels.Count; i++)
            {
                RecordParliamentEvent(labels[i], false);
            }
            Write(st.History);
        }

        public static void Write(IList<ElectionResult> history)
        {
            if (history == null || history.Count == 0) return;

            try
            {
                // Grab city identity quickly on the main thread (cached after first lookup!)
                string cityName;
                string instanceId;
                GetSimulationIdentity(out cityName, out instanceId);

                // If a background write is already in flight, coalesce so we don't queue duplicates
                if (Interlocked.Exchange(ref _writeQueuedFlag, 1) == 1)
                    return;

                // Offload heavy HTML generation & disk I/O to a background worker thread!
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    try
                    {
                        Interlocked.Exchange(ref _writeQueuedFlag, 0);
                        WriteArchiveFilesWorker(cityName, instanceId);
                    }
                    catch (Exception ex)
                    {
                        Debug.LogError(Config.LogPrefix + "Failed to write election archive in background: " + ex);
                    }
                });
            }
            catch (Exception ex)
            {
                Interlocked.Exchange(ref _writeQueuedFlag, 0);
                Debug.LogError(Config.LogPrefix + "Failed to queue election archive write: " + ex);
            }
        }

        /// <summary>
        /// Runs once an election has just been counted. If the user asked for the
        /// archives to be split, everything up to the previous parliament becomes
        /// a closed part file and the live files start again from the new parliament.
        /// </summary>
        public static void SplitAtElectionIfRequested(PoliticsState st)
        {
            if (st == null || !ModSettings.SplitArchivesAtNextElection) return;

            ModSettings.SplitArchivesAtNextElection = false;
            ModSettings.Save();
            if (st.ArchiveSplits == null) st.ArchiveSplits = new List<int>();

            int newParliament = st.History.Count;
            int liveStart = st.ArchiveSplits.Count == 0
                ? 0
                : st.ArchiveSplits[st.ArchiveSplits.Count - 1];
            if (newParliament <= liveStart) return;

            st.ArchiveSplits.Add(newParliament);
            ElectionEngine.ShowToast("Archive split: earlier elections and parliaments are now in part " +
                st.ArchiveSplits.Count + ".");
        }

        /// <summary>
        /// Which parliaments a file covers. Part 0 is the live archive; part k
        /// is the k-th closed file. A split point is the parliament that a new
        /// part started with.
        /// </summary>
        private static void GetPartParliaments(IList<int> splits, int part, int electionCount,
            out int firstParliament, out int lastParliament)
        {
            firstParliament = part == 0
                ? (splits.Count == 0 ? 0 : splits[splits.Count - 1])
                : (part == 1 ? 0 : splits[part - 2]);
            lastParliament = part == 0 ? electionCount : splits[part - 1] - 1;
            firstParliament = Math.Max(0, Math.Min(firstParliament, electionCount));
            lastParliament = Math.Max(firstParliament, Math.Min(lastParliament, electionCount));
        }

        // The instance id goes last, so the city name and the kind of file stay
        // readable at the start of the name.
        private static string PartFileName(string filePrefix, string fileSuffix, string kind, int part)
        {
            return filePrefix + "-" + kind + "-part" + part + fileSuffix + ".html";
        }

        /// <summary>
        /// Links between the live archive files and the closed part files.
        /// </summary>
        private static string BuildPartsNavigation(string filePrefix, string fileSuffix, string kind,
            int thisPart, IList<int> splits, int electionCount)
        {
            if (splits.Count == 0) return "";

            var html = new StringBuilder();
            html.Append("<div class=\"archive-parts\">");
            for (int part = splits.Count; part >= 1; part--)
            {
                if (part == thisPart) continue;

                int firstParliament, lastParliament;
                GetPartParliaments(splits, part, electionCount, out firstParliament, out lastParliament);
                string label = lastParliament <= firstParliament
                    ? "before election " + (lastParliament + 1)
                    : "elections " + (firstParliament + 1) + "-" + lastParliament;
                html.Append("<a class=\"archive-link\" href=\"")
                    .Append(Escape(PartFileName(filePrefix, fileSuffix, kind, part)))
                    .Append("\">Part ").Append(part).Append(" (").Append(Escape(label)).Append(")</a> ");
            }
            if (thisPart != 0)
            {
                html.Append("<a class=\"archive-link\" href=\"")
                    .Append(Escape(filePrefix + "-" + kind + fileSuffix + ".html"))
                    .Append("\">Latest archive</a>");
            }
            html.Append("</div>");
            return html.ToString();
        }

        private static void WriteArchiveFilesWorker(string cityName, string instanceId)
        {
            lock (_fileWriteLock)
            {
                var st = PoliticsState.Instance;
                if (st?.History == null || st.History.Count == 0) return;

                // Take fast thread-safe snapshots of the lists so background iteration never conflicts
                var historySnapshot = new List<ElectionResult>(st.History);
                var billSnapshot = st.ParliamentBillHistory != null
                    ? new List<ParliamentBillRecord>(st.ParliamentBillHistory)
                    : new List<ParliamentBillRecord>();
                var splitsSnapshot = st.ArchiveSplits != null
                    ? new List<int>(st.ArchiveSplits)
                    : new List<int>();
                int electionCount = historySnapshot.Count;

                string directory = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                directory = Path.Combine(directory, "Colossal Order");
                directory = Path.Combine(directory, "Cities_Skylines");
                directory = Path.Combine(directory, "PoliticsMod");
                directory = Path.Combine(directory, "ElectionArchives");
                Directory.CreateDirectory(directory);

                string filePrefix = SanitizeFileName(cityName);
                string fileSuffix = string.IsNullOrEmpty(instanceId)
                    ? ""
                    : "-" + SanitizeFileName(instanceId);

                // Closed parts never change, so a finished part file is only
                // rebuilt when it is missing.
                for (int part = 1; part <= splitsSnapshot.Count; part++)
                {
                    string partElections = PartFileName(filePrefix, fileSuffix, "elections", part);
                    string partBills = PartFileName(filePrefix, fileSuffix, "parliament-bills", part);
                    if (File.Exists(Path.Combine(directory, partElections)) &&
                        File.Exists(Path.Combine(directory, partBills)))
                        continue;

                    int firstParliament, lastParliament;
                    GetPartParliaments(splitsSnapshot, part, electionCount,
                        out firstParliament, out lastParliament);
                    File.WriteAllText(Path.Combine(directory, partElections),
                        BuildHtml(cityName, historySnapshot, partBills, firstParliament, lastParliament,
                            BuildPartsNavigation(filePrefix, fileSuffix, "elections", part, splitsSnapshot, electionCount), part),
                        new UTF8Encoding(false));
                    File.WriteAllText(Path.Combine(directory, partBills),
                        BuildBillsHtml(cityName, billSnapshot, partElections, firstParliament, lastParliament,
                            electionCount, BuildPartsNavigation(filePrefix, fileSuffix, "parliament-bills", part, splitsSnapshot, electionCount), part),
                        new UTF8Encoding(false));
                }

                int liveFirstParliament, liveLastParliament;
                GetPartParliaments(splitsSnapshot, 0, electionCount,
                    out liveFirstParliament, out liveLastParliament);

                string liveElections = filePrefix + "-elections" + fileSuffix + ".html";
                string liveBills = filePrefix + "-parliament-bills" + fileSuffix + ".html";

                string electionHtml = BuildHtml(cityName, historySnapshot, liveBills,
                    liveFirstParliament, liveLastParliament,
                    BuildPartsNavigation(filePrefix, fileSuffix, "elections", 0, splitsSnapshot, electionCount), 0);
                File.WriteAllText(Path.Combine(directory, liveElections), electionHtml, new UTF8Encoding(false));

                string billsHtml = BuildBillsHtml(cityName, billSnapshot, liveElections,
                    liveFirstParliament, liveLastParliament, electionCount,
                    BuildPartsNavigation(filePrefix, fileSuffix, "parliament-bills", 0, splitsSnapshot, electionCount), 0);
                File.WriteAllText(Path.Combine(directory, liveBills), billsHtml, new UTF8Encoding(false));
            }
        }

        private static void GetSimulationIdentity(out string cityName, out string instanceId)
        {
            if (!string.IsNullOrEmpty(_cachedCityName))
            {
                cityName = _cachedCityName;
                instanceId = _cachedInstanceId ?? "";
                return;
            }

            cityName = "City";
            instanceId = "";

            var simulation = SimulationManager.instance;
            if (simulation == null) return;

            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            FieldInfo metadataField = typeof(SimulationManager).GetField("m_metaData", flags);
            if (metadataField == null) return;

            object metadata = metadataField.GetValue(simulation);
            if (metadata == null) return;

            Type metadataType = metadata.GetType();
            FieldInfo cityField = metadataType.GetField("m_CityName", flags);
            FieldInfo instanceField = metadataType.GetField("m_gameInstanceIdentifier", flags);
            string currentCity = cityField != null ? cityField.GetValue(metadata) as string : null;
            string currentInstance = instanceField != null ? instanceField.GetValue(metadata) as string : null;

            if (!string.IsNullOrEmpty(currentCity) && currentCity.Trim().Length > 0) cityName = currentCity;
            if (!string.IsNullOrEmpty(currentInstance) && currentInstance.Trim().Length > 0) instanceId = currentInstance;

            _cachedCityName = cityName;
            _cachedInstanceId = instanceId;
        }

        private static string SanitizeFileName(string value)
        {
            var result = new StringBuilder(value.Length);
            foreach (char c in value)
            {
                if (char.IsLetterOrDigit(c) || c == '-' || c == '_')
                    result.Append(c);
                else if (char.IsWhiteSpace(c))
                    result.Append('_');
            }

            return result.Length == 0 ? "City" : result.ToString();
        }

        private static string BuildHtml(string cityName, IList<ElectionResult> history,
            string billsFileName, int firstParliament, int lastParliament,
            string partsNavigation, int part)
        {
            // Election k is the k-th entry in the history and opens parliament k,
            // so a file covering parliaments a to b holds elections a to b.
            int firstElection = Math.Max(1, firstParliament);
            int lastElection = lastParliament;
            int electionsInFile = Math.Max(0, lastElection - firstElection + 1);

            var html = new StringBuilder(8192);
            html.Append("<!doctype html><html lang=\"en\"><head><meta charset=\"utf-8\">");
            html.Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">");
            html.Append("<title>").Append(Escape(cityName)).Append(" - Election archive</title>");
            html.Append("<style>");
            html.Append("body{margin:0;background:#101827;color:#e5edf7;font:16px/1.5 Segoe UI,Arial,sans-serif}");
            html.Append(".wrap{max-width:1100px;margin:auto;padding:32px 20px 60px}");
            html.Append(".hero{padding:30px;border:1px solid #30415d;border-radius:18px;background:linear-gradient(135deg,#1b3150,#18233a)}");
            html.Append(".eyebrow{color:#9bb5d6;text-transform:uppercase;letter-spacing:.16em;font-size:12px}");
            html.Append("h1{font-size:34px;margin:8px 0}.muted{color:#a9b8cc}.archive-layout{display:grid;grid-template-columns:210px minmax(0,1fr);gap:20px;align-items:start;margin-top:24px}");
            html.Append(".election-nav{position:sticky;top:16px;max-height:calc(100vh - 32px);overflow:auto;padding:14px;border:1px solid #2b3b54;border-radius:14px;background:#172235}");
            html.Append(".election-nav h2{font-size:16px;margin:0 0 10px}.election-nav a{display:block;padding:8px 9px;margin-top:5px;border-radius:8px;background:#202f46;color:#dce9f8;text-decoration:none;font-size:13px}");
            html.Append(".election-nav a:hover{background:#2b4262}.election-nav .winner{display:block;color:#9fb4ce;font-size:11px}.election-list{min-width:0}.election{margin-top:0;margin-bottom:20px;padding:24px;border:1px solid #2b3b54;border-radius:16px;background:#172235;scroll-margin-top:16px}");
            html.Append(".top{display:flex;justify-content:space-between;gap:16px;flex-wrap:wrap;align-items:flex-start}");
            html.Append(".tag{display:inline-block;padding:4px 9px;border-radius:999px;background:#263d5d;color:#c6ddfb;font-size:12px}");
            html.Append(".grid{display:grid;grid-template-columns:repeat(auto-fit,minmax(240px,1fr));gap:12px;margin:18px 0}");
            html.Append(".stat{padding:14px;border-radius:12px;background:#202f46}.stat b{display:block;font-size:20px;margin-top:3px}");
            html.Append("table{width:100%;border-collapse:collapse;margin-top:12px}th,td{text-align:left;padding:10px 8px;border-bottom:1px solid #2d3c52}th{color:#a9b8cc;font-size:12px;text-transform:uppercase}");
            html.Append(".swing-up{color:#7ce2ae}.swing-down{color:#ff9b9b}.swing-flat{color:#a9b8cc}");
            html.Append(".party{white-space:nowrap}.bar{height:7px;margin-top:5px;background:#2a3b54;border-radius:999px;overflow:hidden}.fill{height:100%;border-radius:999px}");
            html.Append(".coalition{color:#7ce2ae;font-size:12px;margin-left:5px}.section{margin-top:20px}.section h3{margin-bottom:3px}");
            html.Append(".archive-link{display:inline-block;padding:10px 20px;margin-top:14px;background:#1f3049;color:#9dc7ff;text-decoration:none;border-radius:10px;font-weight:600;font-size:14px}");
            html.Append(".archive-link:hover{background:#293e5e}.empty{padding:16px;background:#202f46;border-radius:12px}.archive-parts .archive-link{margin-top:8px;margin-right:8px}");
            html.Append("@media(max-width:760px){.archive-layout{grid-template-columns:1fr}.election-nav{position:static;max-height:220px}.election-nav a{display:inline-block;vertical-align:top;min-width:145px;margin-right:5px}}");
            html.Append("@media(max-width:620px){.wrap{padding:16px 10px 40px}.election{padding:16px}h1{font-size:27px}table{font-size:13px}th,td{padding:8px 4px}}");
            html.Append("</style></head><body><main class=\"wrap\">");
            html.Append("<header class=\"hero\"><div class=\"eyebrow\">Cities: Skylines · Politics Mod</div><h1>");
            html.Append(Escape(cityName)).Append(" election archive");
            if (part > 0)
                html.Append(", part ").Append(part.ToString(CultureInfo.InvariantCulture));
            html.Append("</h1><div class=\"muted\">");
            html.Append(electionsInFile.ToString(CultureInfo.InvariantCulture));
            html.Append(electionsInFile == 1 ? " recorded election" : " recorded elections");
            html.Append(part == 0
                ? " · Automatically updated after each election"
                : " · Closed part, covering parliaments " + firstParliament + " to " + lastParliament);
            html.Append("</div>");
            html.Append("<a class=\"archive-link\" href=\"").Append(Escape(billsFileName)).Append("\">View Parliament Bills & Timeline</a>");
            html.Append(partsNavigation);
            html.Append("</header>");

            html.Append("<div class=\"archive-layout\"><nav class=\"election-nav\" aria-label=\"Election index\"><h2>Jump to election</h2>");
            for (int electionIndex = lastElection - 1; electionIndex >= firstElection - 1; electionIndex--)
            {
                ElectionResult result = history[electionIndex];
                if (result == null) continue;
                int number = electionIndex + 1;
                int winner = WinningPartyId(result);
                html.Append("<a href=\"#election-").Append(number.ToString(CultureInfo.InvariantCulture))
                    .Append("\">Election ").Append(number.ToString(CultureInfo.InvariantCulture))
                    .Append("<span class=\"winner\" title=\"")
                    .Append(Escape(GovernmentTypeDescription(result, winner)))
                    .Append("\">Winner: ")
                    .Append(Escape(GovernmentShorthand(result, winner)))
                    .Append("</span></a>");
            }

            html.Append("</nav><div class=\"election-list\">");
            if (electionsInFile == 0)
                html.Append("<p class=\"empty\">No election has been recorded in this part of the archive yet.</p>");
            for (int electionIndex = lastElection - 1; electionIndex >= firstElection - 1; electionIndex--)
            {
                ElectionResult result = history[electionIndex];
                if (result == null) continue;
                ElectionResult previous = electionIndex > 0 ? history[electionIndex - 1] : null;
                AppendElection(html, result, electionIndex + 1, previous);
            }

            html.Append("</div></div></main></body></html>");
            return html.ToString();
        }

        private static string BuildBillsHtml(string cityName,
            IList<ParliamentBillRecord> billHistory, string electionFileName,
            int firstParliament, int lastParliament, int electionCount,
            string partsNavigation, int part)
        {
            var st = PoliticsState.Instance;
            var billsByParliament = new SortedDictionary<int, List<ParliamentBillRecord>>();

            if (billHistory != null)
            {
                foreach (var bill in billHistory)
                {
                    if (bill == null) continue;
                    if (bill.ParliamentNumber < firstParliament || bill.ParliamentNumber > lastParliament)
                        continue;
                    List<ParliamentBillRecord> bills;
                    if (!billsByParliament.TryGetValue(bill.ParliamentNumber, out bills))
                    {
                        bills = new List<ParliamentBillRecord>();
                        billsByParliament.Add(bill.ParliamentNumber, bills);
                    }
                    bills.Add(bill);
                }
            }

            int currentParliament = electionCount;
            for (int p = Math.Min(currentParliament, lastParliament); p >= Math.Max(1, firstParliament); p--)
            {
                if (!billsByParliament.ContainsKey(p))
                    billsByParliament.Add(p, new List<ParliamentBillRecord>());
            }

            bool hasP0 = firstParliament <= 0 &&
                         ((billHistory != null && billHistory.Any(b => b != null && b.ParliamentNumber == 0)) ||
                          (st?.ParliamentTimelineEvents != null && st.ParliamentTimelineEvents.Any(e => e != null && e.ParliamentNumber == 0)) ||
                          (st?.ParliamentPollTimeline != null && st.ParliamentPollTimeline.Any(pt => pt != null && pt.ParliamentNumber == 0)));
            if (hasP0 && !billsByParliament.ContainsKey(0))
            {
                billsByParliament.Add(0, new List<ParliamentBillRecord>());
            }

            var html = new StringBuilder(8192);
            html.Append("<!doctype html><html lang=\"en\"><head><meta charset=\"utf-8\">");
            html.Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">");
            html.Append("<title>").Append(Escape(cityName)).Append(" - Parliament History & Bills</title>");
            html.Append("<style>");
            html.Append("body{margin:0;background:#101827;color:#e5edf7;font:16px/1.5 Segoe UI,Arial,sans-serif}");
            html.Append(".wrap{max-width:1100px;margin:auto;padding:32px 20px 60px}");
            html.Append(".hero{padding:24px;border:1px solid #2b3b54;border-radius:16px;background:#172235;margin-bottom:20px}");
            html.Append(".eyebrow{color:#9bb5d6;text-transform:uppercase;letter-spacing:.16em;font-size:12px}");
            html.Append("h1{font-size:34px;margin:8px 0}h2{margin:0 0 12px}.muted{color:#a9b8cc}");
            html.Append("a{color:#9dc7ff}.term{padding:24px;border:1px solid #2b3b54;border-radius:16px;background:#172235;margin-bottom:20px;scroll-margin-top:16px}");
            html.Append(".party-votes{margin-top:8px;padding:8px;background:#1c2a41;border-radius:8px}.party-votes summary{cursor:pointer;color:#a9b8cc;font-weight:600}.party-votes table{margin-top:6px;width:100%;border-collapse:collapse}.party-votes th,.party-votes td{padding:5px 8px;text-align:left;border-bottom:1px solid #2d3c52}");
            html.Append(".passed{color:#7ce2ae}.failed{color:#ff9b9b}.empty{padding:16px;background:#202f46;border-radius:12px}.vote-tally{color:#dce9f8;font-weight:600}");
            html.Append(".summary{display:grid;grid-template-columns:repeat(auto-fit,minmax(210px,1fr));gap:12px;margin:16px 0}.summary>div,.polling{padding:14px;border-radius:12px;background:#202f46}.summary strong{display:block;font-size:20px}.summary .muted{display:block;font-size:13px}.polling{margin:14px 0}.polling h3{margin:0}.poll-grid{display:grid;grid-template-columns:repeat(auto-fit,minmax(120px,1fr));gap:8px}.poll-grid>div{padding:10px;border-radius:8px;background:#26364d}.poll-grid span{display:block;color:#a9b8cc;font-size:13px}.poll-grid strong{font-size:18px}");
            html.Append(".poll-chart{width:100%;height:auto;display:block;overflow:visible}.poll-chart text{font:11px Segoe UI,Arial,sans-serif;fill:#a9b8cc}.poll-chart .axis{stroke:#71839c;stroke-width:1}.poll-chart .gridline{stroke:#34445b;stroke-width:1}.poll-chart .series{fill:none;stroke-width:2.5;stroke-linejoin:round;stroke-linecap:round}");
            html.Append(".poll-chart .event-line{stroke:#f1bd69;stroke-width:1;stroke-dasharray:3 3}.poll-chart .event-dot{fill:#f1bd69}.poll-chart .event-marker{cursor:pointer}.poll-chart .event-index{font:bold 10px Segoe UI,Arial,sans-serif;fill:#101827;text-anchor:middle}.poll-chart .event-label-bg{fill:#101827;stroke:#f1bd69;stroke-width:1;opacity:0}.poll-chart .event-label{font:bold 11px Segoe UI,Arial,sans-serif;fill:#fff;stroke:#101827;stroke-width:3px;paint-order:stroke;opacity:0}.poll-chart .event-marker:hover .event-label-bg,.poll-chart .event-marker:focus .event-label-bg,.poll-chart .event-marker:hover .event-label,.poll-chart .event-marker:focus .event-label{opacity:1}.poll-legend{display:flex;flex-wrap:wrap;gap:8px 14px;margin-top:8px}.poll-legend span{white-space:nowrap}.poll-legend i{display:inline-block;width:9px;height:9px;border-radius:50%;margin-right:5px}");
            html.Append(".event-list{margin-top:14px;padding:12px;background:#141d2b;border:1px solid #25354c;border-radius:12px}.event-list summary{cursor:pointer;color:#f1bd69;font-weight:600;font-size:15px;outline:none}.event-list ul{list-style:none;padding-left:0;margin:12px 0 0}.event-list li{padding:12px;border-bottom:1px solid #23344d}.event-list li:last-child{border-bottom:none}.event-number{display:inline-block;min-width:22px;color:#f1bd69;font-weight:700}.event-detail{margin:8px 0 0 28px;padding:8px;background:#1b283d;border-radius:8px}.event-detail summary{cursor:pointer;color:#a9b8cc;font-size:13px}.event-detail ul{margin:4px 0 0;padding-left:14px}.event-detail li{padding:4px 0;border-bottom:none;font-size:13px}");
            html.Append(".archive-layout{display:grid;grid-template-columns:210px minmax(0,1fr);gap:20px;align-items:start;margin-top:24px}");
            html.Append(".parliament-nav{position:sticky;top:16px;max-height:calc(100vh - 32px);overflow:auto;padding:14px;border:1px solid #2b3b54;border-radius:14px;background:#172235}");
            html.Append(".parliament-nav h2{font-size:16px;margin:0 0 10px}.parliament-nav a{display:block;padding:8px 9px;margin-top:5px;border-radius:8px;background:#202f46;color:#dce9f8;text-decoration:none;font-size:13px}");
            html.Append(".parliament-nav a:hover{background:#2b4262}.parliament-nav .sub{display:block;color:#9fb4ce;font-size:11px}.parliament-list{min-width:0}");
            html.Append(".archive-link{display:inline-block;padding:8px 14px;margin:10px 8px 0 0;background:#1f3049;color:#9dc7ff;text-decoration:none;border-radius:10px;font-size:14px}");
            html.Append("@media(max-width:760px){.archive-layout{grid-template-columns:1fr}.parliament-nav{position:static;max-height:220px}.parliament-nav a{display:inline-block;vertical-align:top;min-width:145px;margin-right:5px}}");
            html.Append("</style></head><body><main class=\"wrap\"><header class=\"hero\"><div class=\"eyebrow\">Cities: Skylines · Politics Mod</div><h1>");
            html.Append(Escape(cityName)).Append(" parliament bills");
            if (part > 0)
                html.Append(", part ").Append(part.ToString(CultureInfo.InvariantCulture));
            html.Append("</h1>");
            if (part > 0)
                html.Append("<div class=\"muted\">Closed part, covering parliaments ").Append(firstParliament)
                    .Append(" to ").Append(lastParliament).Append("</div>");
            html.Append("<a href=\"").Append(Escape(electionFileName)).Append("\">Back to election archive</a>");
            html.Append(partsNavigation);
            html.Append("</header>");

            if (billsByParliament.Count == 0)
            {
                html.Append("<p class=\"empty\">No parliament terms or bills recorded yet.</p>");
            }
            else
            {
                var parliamentNumbers = new List<int>(billsByParliament.Keys);
                parliamentNumbers.Sort((a, b) => b.CompareTo(a));

                html.Append("<div class=\"archive-layout\"><nav class=\"parliament-nav\" aria-label=\"Parliament index\"><h2>Jump to term</h2>");
                foreach (var pNum in parliamentNumbers)
                {
                    int pCount = billsByParliament[pNum].Count;
                    string sub = pNum == currentParliament ? "Current session" : (pNum < 1 ? "Pre-election" : $"Term {pNum}");
                    string primeMinisters = GetParliamentPrimeMinisterNames(pNum);
                    html.Append("<a href=\"#parliament-").Append(pNum).Append("\">Parliament ").Append(pNum)
                        .Append("<span class=\"sub\">").Append(Escape(primeMinisters))
                        .Append(" government · ").Append(pCount).Append(" bill")
                        .Append(pCount == 1 ? "" : "s").Append("</span></a>");
                }
                html.Append("</nav><div class=\"parliament-list\">");

                foreach (var parliamentNumber in parliamentNumbers)
                {
                    List<ParliamentBillRecord> bills = billsByParliament[parliamentNumber];
                    int passedCount = bills.Count(b => b.Passed);

                    // FIXED: Correctly closed HTML string attribute for id="parliament-X"
                    html.Append("<section class=\"term\" id=\"parliament-").Append(parliamentNumber).Append("\"><div class=\"eyebrow\">Parliament ");
                    html.Append(parliamentNumber).Append(parliamentNumber == currentParliament ? " (Current)" : "").Append("</div><h2>");
                    html.Append(parliamentNumber < 1 ? "Before first recorded election" : "Following election " + parliamentNumber).Append("</h2>");
                    html.Append("<p class=\"muted\">").Append(Escape(GetParliamentPrimeMinisterNames(parliamentNumber))).Append(" government</p><div class=\"summary\">");
                    html.Append("<div><span class=\"muted\">Bill passing rate</span><strong>")
                        .Append(bills.Count > 0 ? ((double)passedCount * 100d / bills.Count).ToString("0.#", CultureInfo.InvariantCulture) + "%" : "N/A")
                        .Append("</strong><span class=\"muted\">")
                        .Append(passedCount).Append(" passed · ").Append(bills.Count - passedCount).Append(" failed</span></div>");
                    html.Append("</div>");

                    AppendParliamentPolling(html, parliamentNumber);
                    AppendParliamentEvents(html, parliamentNumber);

                    html.Append("</section>");
                }

                html.Append("</div></div>");
            }

            html.Append("</main></body></html>");
            return html.ToString();
        }

        private static void AppendPartyVoteBreakdown(StringBuilder html,
            ParliamentBillRecord bill)
        {
            if (bill == null || !bill.HasPartyVoteBreakdown ||
                bill.PartyNames == null || bill.PartyNames.Length == 0 ||
                bill.YesVotesByParty == null || bill.NoVotesByParty == null ||
                bill.AbstainVotesByParty == null ||
                bill.YesVotesByParty.Length < bill.PartyNames.Length ||
                bill.NoVotesByParty.Length < bill.PartyNames.Length ||
                bill.AbstainVotesByParty.Length < bill.PartyNames.Length)
            {
                html.Append(" · <span class=\"muted\">Party breakdown unavailable</span>");
                return;
            }

            html.Append("<details class=\"party-votes\"><summary>Party vote breakdown</summary><table><thead><tr><th>Party</th><th>Yea</th><th>Nay</th><th>Abstain</th></tr></thead><tbody>");
            for (int i = 0; i < bill.PartyNames.Length; i++)
            {
                html.Append("<tr><td>").Append(Escape(bill.PartyNames[i] ?? "Party " + (i + 1)))
                    .Append("</td><td>").Append(bill.YesVotesByParty[i])
                    .Append("</td><td>").Append(bill.NoVotesByParty[i])
                    .Append("</td><td>").Append(bill.AbstainVotesByParty[i])
                    .Append("</td></tr>");
            }
            html.Append("</tbody></table>");
            if (bill.SpeakerTieBreak)
                html.Append("<span class=\"muted\">The Speaker cast the tie-breaking vote as Nay.</span>");
            html.Append("</details>");
        }

        private static void AppendParliamentEvents(StringBuilder html,
            int parliamentNumber)
        {
            List<ArchiveTimelineItem> combinedEvents =
                GetParliamentArchiveEvents(parliamentNumber);
            if (combinedEvents.Count == 0) return;

            html.Append("<details class=\"event-list\"><summary>")
                .Append(combinedEvents.Count.ToString(CultureInfo.InvariantCulture))
                .Append(" session events & passed bills")
                .Append(" · numbers match chart markers</summary><ul>");

            for (int i = 0; i < combinedEvents.Count; i++)
            {
                ArchiveTimelineItem timelineEvent = combinedEvents[i];
                html.Append("<li><span class=\"event-number\">#")
                    .Append((i + 1).ToString(CultureInfo.InvariantCulture))
                    .Append("</span><span class=\"muted\">")
                    .Append(FormatArchiveDate(timelineEvent.DayIndex))
                    .Append(" · </span>");

                if (timelineEvent.AssociatedBill != null)
                {
                    // Unify bills with vote tallies & color badges directly in the dropdown list!
                    ParliamentBillRecord bill = timelineEvent.AssociatedBill;
                    html.Append("<span class=\"").Append(bill.Passed ? "passed" : "failed").Append("\"><strong>")
                        .Append(bill.Passed ? "PASSED: " : "FAILED: ").Append("</strong></span>")
                        .Append("<strong>").Append(Escape(bill.BillName)).Append("</strong> ")
                        .Append("<span class=\"muted\">(").Append(Escape(bill.VoteType)).Append(")</span>");

                    if (bill.HasVoteTally)
                    {
                        html.Append(" · <span class=\"vote-tally\">").Append(bill.YesVotes).Append(" Y · ")
                            .Append(bill.NoVotes).Append(" N · ").Append(bill.AbstainVotes).Append(" A</span>");
                    }
                    AppendPartyVoteBreakdown(html, bill);
                }
                else
                {
                    // Render cabinet reshuffles and other major political shifts
                    html.Append("<strong>").Append(Escape(timelineEvent.Label)).Append("</strong>");

                    if (timelineEvent.CabinetChanges != null)
                    {
                        html.Append("<details class=\"event-detail\"><summary>")
                            .Append(timelineEvent.CabinetChanges.Count.ToString(CultureInfo.InvariantCulture))
                            .Append(" portfolio changes</summary><ul>");
                        for (int changeIndex = 0; changeIndex < timelineEvent.CabinetChanges.Count; changeIndex++)
                        {
                            ParliamentTimelineEvent change = timelineEvent.CabinetChanges[changeIndex];
                            html.Append("<li><span class=\"muted\">")
                                .Append(FormatArchiveDate(GetEventDayIndex(change)))
                                .Append(" · </span>")
                                .Append(Escape(change.Label ?? "Cabinet change"))
                                .Append("</li>");
                        }
                        html.Append("</ul></details>");
                    }

                    if (!string.IsNullOrEmpty(timelineEvent.SpillDetails))
                    {
                        html.Append("<details class=\"event-detail\"><summary>")
                            .Append("Leadership vote details</summary><p style=\"margin:5px 0 0;font-size:13px;color:#a9b8cc;\">")
                            .Append(Escape(timelineEvent.SpillDetails))
                            .Append("</p></details>");
                    }
                }
                html.Append("</li>");
            }
            html.Append("</ul></details>");
        }

        private sealed class ArchiveTimelineItem
        {
            public int DayIndex;
            public string Label;
            public List<ParliamentTimelineEvent> CabinetChanges;
            public string SpillDetails;
            public ParliamentBillRecord AssociatedBill;
        }

        private static string GetParliamentPrimeMinisterNames(int parliamentNumber)
        {
            var st = PoliticsState.Instance;
            var names = new List<string>();
            if (parliamentNumber > 0 && st?.History != null &&
                parliamentNumber <= st.History.Count)
            {
                ElectionResult election = st.History[parliamentNumber - 1];
                AddDistinctPrimeMinisterName(names, election?.PrimeMinisterName);
            }

            if (st?.ParliamentTimelineEvents != null)
            {
                var events = st.ParliamentTimelineEvents
                    .Where(e => e != null &&
                        e.ParliamentNumber == parliamentNumber)
                    .OrderBy(GetEventDayIndex);
                foreach (ParliamentTimelineEvent timelineEvent in events)
                {
                    string label = timelineEvent.Label ?? "";
                    const string formedPrefix = "Government formed: Prime Minister ";
                    const string coalitionPrefix = "Government coalition changed; Prime Minister ";
                    const string oustedPrefix = "PM OUSTED: ";
                    const string leadershipChangePrefix = "PM LEADERSHIP CHANGE: ";
                    if (label.StartsWith(formedPrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        AddDistinctPrimeMinisterName(names, ReadEventName(label, formedPrefix, ";"));
                    }
                    else if (label.StartsWith(coalitionPrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        AddDistinctPrimeMinisterName(names, ReadEventName(label, coalitionPrefix, ";"));
                    }
                    else if (label.StartsWith(oustedPrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        AddDistinctPrimeMinisterName(names, ReadEventName(label, oustedPrefix, " replaces "));
                    }
                    else if (label.StartsWith(leadershipChangePrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        AddDistinctPrimeMinisterName(names, ReadEventName(label, leadershipChangePrefix, " replaces "));
                    }
                }
            }

            return names.Count > 0
                ? string.Join(" / ", names.ToArray())
                : "PM name not recorded";
        }

        private static string ReadEventName(string label, string prefix,
            string terminator)
        {
            if (label.Length <= prefix.Length) return null;
            int end = label.IndexOf(terminator, prefix.Length,
                StringComparison.OrdinalIgnoreCase);
            string name = end >= 0
                ? label.Substring(prefix.Length, end - prefix.Length)
                : label.Substring(prefix.Length);
            name = name.Trim();
            return string.IsNullOrEmpty(name) ||
                string.Equals(name, "not appointed", StringComparison.OrdinalIgnoreCase)
                ? null
                : name;
        }

        private static void AddDistinctPrimeMinisterName(List<string> names,
            string name)
        {
            if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(name.Trim()))
                return;
            name = name.Trim();
            for (int i = 0; i < names.Count; i++)
                if (string.Equals(names[i], name, StringComparison.OrdinalIgnoreCase))
                    return;
            names.Add(name);
        }

        private static List<ArchiveTimelineItem> GetParliamentArchiveEvents(
            int parliamentNumber)
        {
            var st = PoliticsState.Instance;
            var timelineEvents = new List<ParliamentTimelineEvent>();
            if (st?.ParliamentTimelineEvents != null)
            {
                timelineEvents.AddRange(st.ParliamentTimelineEvents.Where(e =>
                    e != null && e.ParliamentNumber == parliamentNumber &&
                    !string.Equals(e.Label, "PM change", StringComparison.OrdinalIgnoreCase) &&
                    GetEventDayIndex(e) >= 0));
            }

            var billLookupByDay = new Dictionary<int, ParliamentBillRecord>();
            if (st?.ParliamentBillHistory != null)
            {
                foreach (ParliamentBillRecord bill in st.ParliamentBillHistory)
                {
                    if (bill == null || bill.ParliamentNumber != parliamentNumber)
                        continue;

                    int dayIndex = bill.DayIndex >= 0
                        ? bill.DayIndex
                        : GetEventDayIndex(new ParliamentTimelineEvent
                        {
                            Year = bill.Year,
                            Month = bill.Month,
                            Day = bill.Day
                        });
                    if (dayIndex < 0) continue;

                    billLookupByDay[dayIndex] = bill;
                }
            }

            timelineEvents.Sort((a, b) =>
                GetEventDayIndex(a).CompareTo(GetEventDayIndex(b)));

            var individualEvents = new List<ArchiveTimelineItem>();
            var governmentChanges = new List<ParliamentTimelineEvent>();
            var shadowChanges = new List<ParliamentTimelineEvent>();

            for (int i = 0; i < timelineEvents.Count; i++)
            {
                ParliamentTimelineEvent timelineEvent = timelineEvents[i];
                if (IsCabinetChange(timelineEvent.Label))
                {
                    if (IsShadowCabinetChange(timelineEvent.Label))
                        shadowChanges.Add(timelineEvent);
                    else
                        governmentChanges.Add(timelineEvent);
                    continue;
                }

                string eventLabel = timelineEvent.Label ?? "Parliament event";
                const string voteDetailsSeparator = " | Leadership vote: ";
                int voteDetailsIndex = eventLabel.IndexOf(
                    voteDetailsSeparator, StringComparison.Ordinal);

                individualEvents.Add(new ArchiveTimelineItem
                {
                    DayIndex = GetEventDayIndex(timelineEvent),
                    Label = voteDetailsIndex >= 0
                        ? eventLabel.Substring(0, voteDetailsIndex)
                        : eventLabel,
                    SpillDetails = voteDetailsIndex >= 0
                        ? eventLabel.Substring(voteDetailsIndex + voteDetailsSeparator.Length)
                        : null
                });
            }

            // Grouped per side so a shadow resignation never lands inside a government reshuffle, or vice versa.
            AppendCabinetReshuffleEvents(individualEvents, governmentChanges,
                "Government cabinet reshuffled");
            AppendCabinetReshuffleEvents(individualEvents, shadowChanges,
                "Shadow cabinet reshuffled");

            foreach (KeyValuePair<int, ParliamentBillRecord> kvp in billLookupByDay)
            {
                individualEvents.Add(new ArchiveTimelineItem
                {
                    DayIndex = kvp.Key,
                    AssociatedBill = kvp.Value
                });
            }

            individualEvents.Sort((a, b) => a.DayIndex.CompareTo(b.DayIndex));
            return individualEvents;
        }

        private static void AppendCabinetReshuffleEvents(
            List<ArchiveTimelineItem> individualEvents,
            List<ParliamentTimelineEvent> cabinetChanges,
            string reshuffleLabel)
        {
            int cabinetIndex = 0;
            while (cabinetIndex < cabinetChanges.Count)
            {
                int groupEnd = cabinetIndex + 1;
                int groupStartDay = GetEventDayIndex(cabinetChanges[cabinetIndex]);
                while (groupEnd < cabinetChanges.Count &&
                    GetEventDayIndex(cabinetChanges[groupEnd]) - groupStartDay <= 7)
                {
                    groupEnd++;
                }

                int groupCount = groupEnd - cabinetIndex;
                if (groupCount == 1)
                {
                    ParliamentTimelineEvent cabinetEvent = cabinetChanges[cabinetIndex];
                    individualEvents.Add(new ArchiveTimelineItem
                    {
                        DayIndex = GetEventDayIndex(cabinetEvent),
                        Label = cabinetEvent.Label ?? "Cabinet change"
                    });
                }
                else
                {
                    individualEvents.Add(new ArchiveTimelineItem
                    {
                        DayIndex = GetEventDayIndex(
                            cabinetChanges[cabinetIndex + (groupCount - 1) / 2]),
                        Label = reshuffleLabel,
                        CabinetChanges = cabinetChanges.GetRange(cabinetIndex, groupCount)
                    });
                }
                cabinetIndex = groupEnd;
            }
        }

        private static bool IsShadowCabinetChange(string label)
        {
            return !string.IsNullOrEmpty(label) &&
                label.IndexOf("shadow", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsCabinetChange(string label)
        {
            if (string.IsNullOrEmpty(label)) return false;
            return label.IndexOf(" appointed:", StringComparison.OrdinalIgnoreCase) >= 0 ||
                label.IndexOf(" appointed shadow", StringComparison.OrdinalIgnoreCase) >= 0 ||
                label.IndexOf(" dismissed:", StringComparison.OrdinalIgnoreCase) >= 0 ||
                label.EndsWith(" dismissed", StringComparison.OrdinalIgnoreCase) ||
                label.IndexOf(" resigned as ", StringComparison.OrdinalIgnoreCase) >= 0 ||
                string.Equals(label, "Government cabinet reshuffled", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(label, "Government cabinet reshuffled (", StringComparison.OrdinalIgnoreCase) ||
                label.StartsWith("Shadow cabinet reshuffled", StringComparison.OrdinalIgnoreCase) ||
                (label.StartsWith("Prime Minister ", StringComparison.OrdinalIgnoreCase) &&
                 label.IndexOf(" removed from ministerial office", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private static int GetEventDayIndex(ParliamentTimelineEvent timelineEvent)
        {
            if (timelineEvent == null) return -1;
            if (timelineEvent.DayIndex >= 0) return timelineEvent.DayIndex;
            try
            {
                return (int)(new DateTime(timelineEvent.Year, timelineEvent.Month,
                    timelineEvent.Day).Ticks / TimeSpan.TicksPerDay);
            }
            catch (ArgumentOutOfRangeException)
            {
                return -1;
            }
        }

        private static string FormatArchiveDate(int dayIndex)
        {
            try
            {
                return new DateTime((long)dayIndex * TimeSpan.TicksPerDay)
                    .ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            }
            catch (ArgumentOutOfRangeException)
            {
                return "Date unavailable";
            }
        }

        private static void AppendParliamentPolling(StringBuilder html, int parliamentNumber)
        {
            var st = PoliticsState.Instance;
            ParliamentPollSummary summary = st?.ParliamentPollingHistory?.LastOrDefault(s => s.ParliamentNumber == parliamentNumber);
            var points = new List<ParliamentPollPoint>();
            if (st?.ParliamentPollTimeline != null)
            {
                foreach (var point in st.ParliamentPollTimeline)
                {
                    if (point != null && point.ParliamentNumber == parliamentNumber &&
                        point.ShareByParty != null)
                        points.Add(point);
                }
            }

            if ((summary == null || summary.SampleCount <= 0) && points.Count > 0)
            {
                int pCount = Config.Parties.Length;
                float[] totals = new float[pCount];
                for (int i = 0; i < points.Count; i++)
                {
                    float[] shares = points[i].ShareByParty;
                    for (int pId = 0; pId < pCount && pId < shares.Length; pId++)
                    {
                        totals[pId] += shares[pId];
                    }
                }
                summary = new ParliamentPollSummary
                {
                    ParliamentNumber = parliamentNumber,
                    SampleCount = points.Count,
                    TotalShareByParty = totals
                };
            }

            html.Append("<div class=\"polling\"><h3>Polling during this parliament</h3>");
            if (summary == null || summary.SampleCount <= 0 || summary.TotalShareByParty == null || summary.TotalShareByParty.Length == 0)
            {
                html.Append("<p class=\"muted\">No daily polling data recorded for this parliament.</p></div>");
                return;
            }

            html.Append("<p class=\"muted\">Average share across ").Append(summary.SampleCount).Append(" daily poll").Append(summary.SampleCount == 1 ? "" : "s").Append(".</p><div class=\"poll-grid\">");
            int partyCount = Math.Min(summary.TotalShareByParty.Length, Config.Parties.Length);
            for (int i = 0; i < partyCount; i++)
            {
                double average = (double)summary.TotalShareByParty[i] / summary.SampleCount;
                html.Append("<div><span>").Append(Escape(Config.Parties[i].ShortName)).Append("</span><strong>").Append((average * 100d).ToString("0.0")).Append("%</strong></div>");
            }
            html.Append("</div>");

            AppendPollingChart(html, parliamentNumber, points);
            html.Append("</div>");
        }

        private static void AppendPollingChart(StringBuilder html, int parliamentNumber,
            List<ParliamentPollPoint> points)
        {
            var st = PoliticsState.Instance;
            if (points.Count == 0) return;

            points.Sort((a, b) => a.DayIndex.CompareTo(b.DayIndex));
            const int maxChartPoints = 120;
            if (points.Count > maxChartPoints)
            {
                var sampledPoints = new List<ParliamentPollPoint>(maxChartPoints);
                for (int i = 0; i < maxChartPoints; i++)
                {
                    int sourceIndex = (int)((long)i * (points.Count - 1) /
                        (maxChartPoints - 1));
                    sampledPoints.Add(points[sourceIndex]);
                }
                points = sampledPoints;
            }
            
            List<ArchiveTimelineItem> events =
                GetParliamentArchiveEvents(parliamentNumber);

            int firstDay = events.Count > 0 ? Math.Min(points[0].DayIndex, events[0].DayIndex) : points[0].DayIndex;
            int lastDay = events.Count > 0 ? Math.Max(points[points.Count - 1].DayIndex, events[events.Count - 1].DayIndex) : points[points.Count - 1].DayIndex;
            int daySpan = Math.Max(1, lastDay - firstDay);

            const int width = 960, height = 310, left = 54, right = 18, top = 34, bottom = 32;
            int plotWidth = width - left - right;
            int plotHeight = height - top - bottom;
            
            double xMultiplier = (double)plotWidth / daySpan;
            double yMultiplier = plotHeight;

            Func<int, double> xForDay = dayIndex => left + Math.Max(0, Math.Min(daySpan, dayIndex - firstDay)) * xMultiplier;
            Func<double, double> yForShare = share => top + (1d - Math.Max(0d, Math.Min(1d, share))) * yMultiplier;
            
            html.Append("<h4>Polling trend and parliament events</h4><svg class=\"poll-chart\" viewBox=\"0 0 ").Append(width).Append(" ").Append(height).Append("\" role=\"img\">");

            for (int tick = 0; tick <= 4; tick++)
            {
                double y = yForShare(tick * 0.25d);
                html.Append("<line class=\"gridline\" x1=\"").Append(left).Append("\" y1=\"").Append(y.ToString("F1", CultureInfo.InvariantCulture)).Append("\" x2=\"").Append(width - right).Append("\" y2=\"").Append(y.ToString("F1", CultureInfo.InvariantCulture)).Append("\"/><text x=\"").Append(left - 8).Append("\" y=\"").Append(y + 4).Append("\" text-anchor=\"end\">").Append(tick * 25).Append("%</text>");
            }
            html.Append("<line class=\"axis\" x1=\"").Append(left).Append("\" y1=\"").Append(top).Append("\" x2=\"").Append(left).Append("\" y2=\"").Append(height - bottom).Append("\"/><line class=\"axis\" x1=\"").Append(left).Append("\" y1=\"").Append(height - bottom).Append("\" x2=\"").Append(width - right).Append("\" y2=\"").Append(height - bottom).Append("\"/>");

            int dayTicks = Math.Min(6, daySpan + 1);
            for (int tick = 0; tick < dayTicks; tick++)
            {
                int dayOffset = dayTicks == 1 ? 0 : (int)Math.Round(tick * (double)daySpan / (dayTicks - 1));
                double x = left + dayOffset * xMultiplier;
                html.Append("<line class=\"axis\" x1=\"").Append(x.ToString("F1", CultureInfo.InvariantCulture)).Append("\" y1=\"").Append(height - bottom).Append("\" x2=\"").Append(x.ToString("F1", CultureInfo.InvariantCulture)).Append("\" y2=\"").Append(height - bottom + 4).Append("\"/><text x=\"").Append(x.ToString("F1", CultureInfo.InvariantCulture)).Append("\" y=\"").Append(height - 8).Append("\" text-anchor=\"middle\">Day ").Append(dayOffset).Append("</text>");
            }
            html.Append("<text x=\"").Append(width / 2).Append("\" y=\"").Append(height - 1).Append("\" text-anchor=\"middle\">Days in parliament</text>");

            int partyCount = Config.Parties.Length;

            const int windowSize = 5;
            for (int partyId = 0; partyId < partyCount; partyId++)
            {
                var path = new StringBuilder();
                int validPointsCount = 0;

                for (int i = 0; i < points.Count; i++)
                {
                    double sum = 0;
                    int count = 0;
                    
                    int start = Math.Max(0, i - windowSize / 2);
                    int end = Math.Min(points.Count - 1, i + windowSize / 2);

                    for (int k = start; end >= k; k++)
                    {
                        float[] shares = points[k].ShareByParty;
                        if (partyId < shares.Length)
                        {
                            sum += shares[partyId];
                            count++;
                        }
                    }

                    if (count > 0)
                    {
                        double smoothedShare = sum / count;
                        double x = xForDay(points[i].DayIndex);
                        double y = yForShare(smoothedShare);
                        
                        path.Append(validPointsCount == 0 ? "M" : "L")
                            .Append(x.ToString("F1", CultureInfo.InvariantCulture)).Append(",")
                            .Append(y.ToString("F1", CultureInfo.InvariantCulture));
                            
                        validPointsCount++;
                    }
                }

                if (path.Length > 0)
                {
                    html.Append("<path class=\"series\" stroke=\"").Append(PartyColor(null, partyId)).Append("\" d=\"").Append(path).Append("\"/>");
                }
            }

            for (int eventIndex = 0; eventIndex < events.Count; eventIndex++)
            {
                ArchiveTimelineItem timelineEvent = events[eventIndex];
                double x = xForDay(timelineEvent.DayIndex);
                string date = FormatArchiveDate(timelineEvent.DayIndex);
                string accessibleLabel = "#" +
                    (eventIndex + 1).ToString(CultureInfo.InvariantCulture) + " " +
                    date + ": " + (timelineEvent.AssociatedBill != null ? timelineEvent.AssociatedBill.BillName : timelineEvent.Label);
                int labelWidth = Math.Min(440,
                    Math.Max(90, (timelineEvent.AssociatedBill != null ? timelineEvent.AssociatedBill.BillName.Length : timelineEvent.Label.Length) * 7 + 16));
                double labelX = Math.Max(left,
                    Math.Min(width - right - labelWidth, x + 7d));

                html.Append("<g class=\"event-marker\" tabindex=\"0\"><title>")
                    .Append(Escape(accessibleLabel))
                    .Append("</title><line class=\"event-line\" x1=\"")
                    .Append(x.ToString("F1", CultureInfo.InvariantCulture))
                    .Append("\" y1=\"").Append(top)
                    .Append("\" x2=\"").Append(x.ToString("F1", CultureInfo.InvariantCulture))
                    .Append("\" y2=\"").Append(height - bottom)
                    .Append("\"/><circle class=\"event-dot\" cx=\"")
                    .Append(x.ToString("F1", CultureInfo.InvariantCulture))
                    .Append("\" cy=\"").Append(top).Append("\" r=\"5\"/>")
                    .Append("<text class=\"event-index\" x=\"")
                    .Append(x.ToString("F1", CultureInfo.InvariantCulture))
                    .Append("\" y=\"").Append(top + 3).Append("\">")
                    .Append((eventIndex + 1).ToString(CultureInfo.InvariantCulture))
                    .Append("</text><rect class=\"event-label-bg\" x=\"")
                    .Append(labelX.ToString("F1", CultureInfo.InvariantCulture))
                    .Append("\" y=\"").Append(top + 6).Append("\" width=\"")
                    .Append(labelWidth).Append("\" height=\"20\" rx=\"4\"/>")
                    .Append("<text class=\"event-label\" x=\"")
                    .Append((labelX + 6).ToString("F1", CultureInfo.InvariantCulture))
                    .Append("\" y=\"").Append(top + 20).Append("\">")
                    .Append(Escape(timelineEvent.AssociatedBill != null ? timelineEvent.AssociatedBill.BillName : timelineEvent.Label))
                    .Append("</text></g>");
            }

            html.Append("</svg><script>document.querySelectorAll('.event-marker').forEach(function(m){m.addEventListener('mouseenter',function(){m.parentNode.appendChild(m);});m.addEventListener('focus',function(){m.parentNode.appendChild(m);});});</script><div class=\"poll-legend\">");
            for (int partyId = 0; partyId < partyCount; partyId++)
            {
                html.Append("<span><i style=\"background:").Append(PartyColor(null, partyId)).Append("\"></i>").Append(Escape(Config.Parties[partyId].ShortName)).Append("</span>");
            }
            html.Append("</div>");
        }

        private static void AppendElection(StringBuilder html, ElectionResult result, int number,
            ElectionResult previous)
        {
            html.Append("<article class=\"election\" id=\"election-").Append(number).Append("\"><div class=\"top\"><div><div class=\"eyebrow\">Election ").Append(number).Append("</div><h2>").Append(FormatDate(result)).Append("</h2></div>");
            if (result.IsSnapElection)
            {
                string snapLabel = result.SnapElectionCause == SnapElectionCause.PrimeMinister ? "Snap election (called by PM)"
                                 : result.SnapElectionCause == SnapElectionCause.ConfidenceVote ? "Snap election (from confidence vote)"
                                 : result.SnapElectionCause == SnapElectionCause.FailedBudgetVote ? "Snap election (from failed budget vote)"
                                 : "Snap election";
                html.Append("<span class=\"tag\">").Append(Escape(snapLabel)).Append("</span>");
            }
            html.Append("</div><div class=\"grid\">");
            AppendStat(html, "Turnout", Percent(result.Turnout));
            AppendStat(html, "Preceding parliament", result.PreviousParliamentDays > 0 ? result.PreviousParliamentDays.ToString() + " days" : "No prior term recorded");
            AppendStat(html, "Government formed", CoalitionNames(result, result.CoalitionPartyIds));
            string primeMinisterName = result.PrimeMinisterName;
            if (string.IsNullOrEmpty(primeMinisterName))
                primeMinisterName = GetParliamentPrimeMinisterNames(number);
            AppendStat(html, "Prime Minister",
                string.IsNullOrEmpty(primeMinisterName) ||
                string.Equals(primeMinisterName, "PM name not recorded", StringComparison.Ordinal)
                ? "PM name not recorded"
                : primeMinisterName);
            html.Append("</div>");

            html.Append("<section class=\"section\"><h3>Election result</h3>");
            if (result.PreElectionPollByParty != null && result.PreElectionPollByParty.Length > 0)
            {
                html.Append("<div class=\"muted\">Final opinion poll · ");
                html.Append(result.PollingDaysBeforeElection < 0 ? "timing unavailable"
                          : result.PollingDaysBeforeElection == 0 ? "election day"
                          : result.PollingDaysBeforeElection.ToString() + " day(s) before the election");
                html.Append("</div>");
            }
            html.Append("<table><thead><tr><th>Party</th><th>Final poll</th><th>Vote share</th><th>Swing (pp)</th><th>Seats</th></tr></thead><tbody>");
            int partyCount = result.SeatsByParty?.Length ?? 0;
            for (int partyId = 0; partyId < partyCount; partyId++)
            {
                float poll = result.PreElectionPollByParty != null && partyId < result.PreElectionPollByParty.Length ? result.PreElectionPollByParty[partyId] : 0f;
                float vote = result.VoteShareByParty != null && partyId < result.VoteShareByParty.Length ? result.VoteShareByParty[partyId] : 0f;
                html.Append("<tr><td class=\"party\"><span style=\"color:").Append(PartyColor(result, partyId)).Append("\">●</span> ").Append(Escape(PartyName(result, partyId, true)));
                if (result.CoalitionPartyIds != null && result.CoalitionPartyIds.Contains(partyId)) html.Append("<span class=\"coalition\">GOV</span>");
                html.Append("</td><td>");
                if (poll > 0)
                {
                    html.Append(Percent(poll));
                    AppendBar(html, result, partyId, poll);
                }
                else html.Append("—");
                html.Append("</td><td>").Append(Percent(vote));
                AppendBar(html, result, partyId, vote);
                html.Append("</td><td>");
                AppendSwing(html, result, previous, partyId, vote);
                html.Append("</td><td>").Append(result.SeatsByParty[partyId]).Append("</td></tr>");
            }
            html.Append("</tbody></table></section>");
            html.Append("</article>");
        }

        private static int WinningPartyId(ElectionResult result)
        {
            if (result?.SeatsByParty == null || result.SeatsByParty.Length == 0) return -1;
            int winner = 0;
            for (int i = 1; i < result.SeatsByParty.Length; i++)
                if (result.SeatsByParty[i] > result.SeatsByParty[winner]) winner = i;
            return winner;
        }

        private static string GovernmentShorthand(ElectionResult result, int winner)
        {
            if (winner < 0) return "No result";
            bool coalition = result.CoalitionPartyIds != null && result.CoalitionPartyIds.Count > 1;
            int governmentSeats = GetGovernmentSeats(result);
            return PartyName(result, winner, true) + (coalition ? " COL " : " ") + (HasGovernmentMajority(result, governmentSeats) ? "MAJ" : "MIN");
        }

        private static string GovernmentTypeDescription(ElectionResult result, int winner)
        {
            if (winner < 0) return "No election result";
            bool coalition = result.CoalitionPartyIds != null && result.CoalitionPartyIds.Count > 1;
            int governmentSeats = GetGovernmentSeats(result);
            return PartyName(result, winner, false) + (coalition ? " coalition" : " single-party") + (HasGovernmentMajority(result, governmentSeats) ? " majority" : " minority") + " government";
        }

        private static int GetGovernmentSeats(ElectionResult result)
        {
            int seats = 0;
            if (result.CoalitionPartyIds != null)
            {
                foreach (int partyId in result.CoalitionPartyIds)
                {
                    if (partyId >= 0 && partyId < result.SeatsByParty.Length)
                        seats += result.SeatsByParty[partyId];
                }
            }
            return seats;
        }
        
        private static bool HasGovernmentMajority(ElectionResult result, int governmentSeats)
        {
            return governmentSeats * 2 > result.SeatsByParty.Sum(s => s);
        }

        private static void AppendSwing(StringBuilder html, ElectionResult result, ElectionResult previous, int partyId, float voteShare)
        {
            if (previous == null)
            {
                html.Append("<span class=\"swing-flat\">—</span>");
                return;
            }
            if (!TryFindPreviousParty(previous, result, partyId, out int previousPartyId))
            {
                html.Append("<span class=\"swing-flat\">New</span>");
                return;
            }
            float previousShare = previous.VoteShareByParty != null && previousPartyId < previous.VoteShareByParty.Length ? previous.VoteShareByParty[previousPartyId] : 0f;
            float swing = (voteShare - previousShare) * 100f;
            string cssClass = swing > 0.01f ? "swing-up" : swing < -0.01f ? "swing-down" : "swing-flat";
            html.Append("<span class=\"").Append(cssClass).Append("\">").Append(swing.ToString("+0.0;-0.0;0.0")).Append(" pp</span>");
        }
        
        private static bool TryFindPreviousParty(ElectionResult previous, ElectionResult current, int partyId, out int previousPartyId)
        {
            previousPartyId = -1;
            string fullName = GetStoredPartyName(current.PartyFullNames, partyId);
            if (string.IsNullOrEmpty(fullName)) return false;
            for (int i = 0; i < (previous.PartyFullNames?.Length ?? 0); i++)
            {
                if (string.Equals(fullName, previous.PartyFullNames[i], StringComparison.OrdinalIgnoreCase))
                {
                    previousPartyId = i;
                    return true;
                }
            }
            return false;
        }

        private static string GetStoredPartyName(string[] names, int partyId)
        {
            return names != null && partyId >= 0 && partyId < names.Length ? names[partyId] : null;
        }

        private static void AppendStat(StringBuilder html, string label, string value)
        {
            html.Append("<div class=\"stat\"><span class=\"muted\">").Append(Escape(label)).Append("</span><b>").Append(Escape(value)).Append("</b></div>");
        }

        private static void AppendBar(StringBuilder html, ElectionResult result, int partyId, float value)
        {
            html.Append("<div class=\"bar\"><div class=\"fill\" style=\"width:").Append(Mathf.Clamp(value * 100f, 0f, 100f).ToString("F1", CultureInfo.InvariantCulture)).Append("%;background:").Append(PartyColor(result, partyId)).Append("\"></div></div>");
        }

        private static string CoalitionNames(ElectionResult result, IList<int> coalition)
        {
            if (coalition == null || coalition.Count == 0) return "No government formed";
            return string.Join(" + ", coalition.Select(id => PartyName(result, id, false)).ToArray());
        }
        
        private static string PartyName(ElectionResult result, int partyId, bool shortName)
        {
            string[] names = shortName ? result.PartyShortNames : result.PartyFullNames;
            if (names != null && partyId >= 0 && partyId < names.Length && !string.IsNullOrEmpty(names[partyId]))
                return names[partyId];
            if (partyId >= 0 && partyId < Config.Parties.Length)
                return shortName ? Config.Parties[partyId].ShortName : Config.Parties[partyId].FullName;
            return "Party " + (partyId + 1);
        }

        private static string PartyColor(ElectionResult result, int partyId)
        {
            if (result?.PartyColors != null && partyId >= 0 && partyId < result.PartyColors.Length)
                return "#" + ((result.PartyColors[partyId] >> 8) & 0xFFFFFF).ToString("X6");
            if (partyId >= 0 && partyId < Config.Parties.Length)
            {
                var c = Config.Parties[partyId].Color;
                return "#" + c.r.ToString("X2") + c.g.ToString("X2") + c.b.ToString("X2");
            }
            return "#8b9bb4";
        }

        private static string Percent(float value)
        {
            return (value * 100f).ToString("0.0", CultureInfo.InvariantCulture) + "%";
        }

        private static string FormatDate(ElectionResult result)
        {
            return new DateTime(result.Year, result.Month, Math.Max(1, result.Day)).ToString("d MMMM yyyy", CultureInfo.InvariantCulture);
        }

        private static string Escape(string value)
        {
            return value?.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;").Replace("'", "&#39;") ?? "";
        }
    }
}
