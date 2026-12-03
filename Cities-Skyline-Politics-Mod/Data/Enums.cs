using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using ColossalFramework;
using ColossalFramework.IO;
using ColossalFramework.Math;
using ColossalFramework.UI;
using HarmonyLib;
using ICities;
using UnityEngine;

namespace PoliticsMod
{


    // ========================================================================
    //  STATE - central singleton holding the live simulation state.
    // ========================================================================
    public enum ElectionPhase
    {
        Idle,           // waiting for next term
        Campaign,       // campaign running, voters drifting toward parties
        Voting,         // voting day (instant tally)
        Forming,        // coalition negotiations
        Governing,      // coalition in place, governing
        Failed          // no coalition possible - cooldown before re-election
    }



    public enum OverlayMode
    {
        Off = 0,
        Party = 1,
        Turnout = 2,
        Satisfaction = 3
    }



    // ========================================================================
    //  GRIEVANCES - issues a citizen cares about, derived from real game state.
    //  A citizen's grievance set steers their vote toward parties that offer
    //  remedies (tax cuts, budget boosts, etc.).
    // ========================================================================
public enum Grievance
{
    None = 0,
    HighTaxes = 1,
    PoorHealth = 2,
    HighCrime = 3,
    PoorEducation = 4,
    Unemployed = 5,
    Pollution = 6,
    LowLandValue = 7,
    NoiseOrTrash = 8,
    IncumbentFatigue = 9,
    BrokenPromises = 10,
    LeaderFatigue = 11,
    Believability = 12
}

public enum MinistryRole
{
    None = 0,
    Chancellor = 1,
    Energy = 2,
    Water = 3,
    Health = 4,
    Industry = 5,
    Transport = 6,
    HomeSecretary = 7,
    Education = 8,
    Culture = 9
}


    // How a party feels about a given vanilla policy.
    //   Neutral = don't touch when elected
    //   Support = enact when elected
    //   Oppose  = repeal when elected, regardless of who enacted it
    public enum PolicyStance
    {
        Neutral = 0,
        Support = 1,
        Oppose  = 2,
    }

    public enum SnapElectionCause
    {
        None = 0,
        PrimeMinister = 1,
        ConfidenceVote = 2,
        FailedBudgetVote = 3
    }
}
