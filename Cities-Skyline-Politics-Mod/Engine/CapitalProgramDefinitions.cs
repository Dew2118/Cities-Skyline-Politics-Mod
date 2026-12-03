using System;

namespace PoliticsMod
{
    /// <summary>
    /// Defines the distinct portfolios for capital infrastructure spending.
    /// 'None' is used for assets that do not fall under any capital program (e.g., local roads).
    /// </summary>
    public enum InfraPortfolioType
    {
        None = 0,
        Electricity = 1,
        WaterAndSewage = 2,
        CivicServices = 3,
        PublicTransit = 4,
        CampusAndIndustries = 5,
        ParksAndMonuments = 6,
        HighwaysAndInterchanges = 7,
        MasterExpansion = 8, // Core utilities (pipes/power lines)
        Education = 9        // NEW: Elementary, High School, Universities, and Libraries
    }

    [Serializable]
    public class CapitalProgramInstance
    {
        public int BillId;
        public string Title;
        public InfraPortfolioType Portfolio;
        
        public long AuthorizedBudget;
        public long SpentAmount;

        public float TotalDays;
        public float DaysRemaining;

        public long RemainingBudget => AuthorizedBudget - SpentAmount;
        public bool IsOverspent => SpentAmount > AuthorizedBudget;
        public bool IsActive => DaysRemaining > 0;

        // Overbudget Broken Promise compliance tracking variables
        public bool HasTriggeredOverbudget;
        public long LastOverbudgetCost;
        public bool IsFinanciallySettled;
    }
}
