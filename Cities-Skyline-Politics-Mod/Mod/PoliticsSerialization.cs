using System;
using System.IO;
using ColossalFramework.IO;
using ICities;
using UnityEngine;

namespace PoliticsMod
{
    public class PoliticsSerialization : SerializableDataExtensionBase
    {
        public const string DataId = "PoliticsMod.v1";
        
        // v51 records stage 2 of each election (final "why people voted" tally
        // and the votes moved by each trend cause).
        public const uint DataVersion = 51;

        public override void OnLoadData()
        {
            base.OnLoadData();
            if (PoliticsState.Instance == null) PoliticsState.Instance = new PoliticsState();

            byte[] bytes = null;
            try
            {
                bytes = serializableDataManager.LoadData(DataId);
            }
            catch (Exception e)
            {
                Debug.LogError(Config.LogPrefix + "LoadData(" + DataId + ") threw: " + e);
            }

            if (bytes == null || bytes.Length == 0)
            {
                PoliticsUserMod.Log("No saved politics data; starting fresh.");
                CabinetEngine.ResetSampleHistory();
                CaucusEngine.EnsureCaucuses();
                return;
            }

            var tempState = new PoliticsState();
            try
            {
                using (var stream = new MemoryStream(bytes))
                {
                    var s = DataSerializer.Deserialize<PoliticsSaveBlob>(stream, DataSerializer.Mode.Memory);
                    if (s == null) throw new Exception("Deserialize returned null blob");
                    s.Apply(tempState);
                }
            }
            catch (Exception e)
            {
                Debug.LogError(Config.LogPrefix +
                    "Failed to load save data (" + bytes.Length + " bytes). " +
                    "Keeping fresh state. Error: " + e);
                CaucusEngine.EnsureCaucuses();
                return;
            }

            PoliticsState.Instance = tempState;
            ElectionArchive.Write(PoliticsState.Instance.History);

            try
            {
                int caucusCount = PoliticsState.Instance.Caucuses != null ? PoliticsState.Instance.Caucuses.Count : 0;
                PoliticsUserMod.Log("Loaded politics state (" + bytes.Length + " bytes) | " +
                    "Day=" + (int)PoliticsState.Instance.DaysSinceLastElection +
                    "/" + (int)RuntimeConfig.TermLengthDays +
                    ", Phase=" + PoliticsState.Instance.Phase +
                    ", Elections=" + PoliticsState.Instance.History.Count +
                    ", Caucuses=" + caucusCount +
                    ", WeeklyBase=" + PoliticsState.Instance.LastBudgetSurplus +
                    ", HasWeeklyBase=" + PoliticsState.Instance.HasBudgetBaseline);
            }
            catch { }
        }

        public override void OnSaveData()
        {
            base.OnSaveData();
            if (PoliticsState.Instance == null) return;

            try
            {
                // 1. Ensure caucuses exist and are synchronized before saving
                CaucusEngine.EnsureCaucuses();

                // 2. Ensure HTML archive files are updated before writing save blob
                ElectionArchive.Write(PoliticsState.Instance.History);

                // 3. Serialize full binary state with the current version
                var blob = PoliticsSaveBlob.From(PoliticsState.Instance);
                byte[] bytes;
                using (var stream = new MemoryStream())
                {
                    DataSerializer.Serialize(stream, DataSerializer.Mode.Memory, DataVersion, blob);
                    bytes = stream.ToArray();
                }

                serializableDataManager.SaveData(DataId, bytes);
                PoliticsUserMod.Log("Saved politics state (" + bytes.Length +
                    " bytes) successfully with Version " + DataVersion +
                    ", WeeklyBase=" + PoliticsState.Instance.LastBudgetSurplus +
                    ", HasWeeklyBase=" + PoliticsState.Instance.HasBudgetBaseline);
            }
            catch (Exception e)
            {
                Debug.LogError(Config.LogPrefix + "Failed to save data: " + e);
            }
        }
    }
}
