using System.Collections.Generic;
using System.Linq;

namespace AmicosSatchel.Modules.HousingCompanion.Data;

/// <summary>Ready-made checklists to start from. Each one is copied, so you can change it freely.</summary>
public static class ChecklistTemplates {
    public static readonly IReadOnlyList<(string Title, string[] Items)> All = [
        ("Before entering the lottery", [
            "Find open plots (PaissaHouse shows them across your data center)",
            "Read the placard: plot size, price and whether it's for individuals or Free Companies",
            "Have the full price ready: it's held as a deposit until the results",
            "Check this character (or your FC) can buy another estate of this kind",
            "Enter at the placard during the entry period",
            "Add the entry to the Housing Companion's Lottery tab",
        ]),
        ("After winning a plot", [
            "Claim the plot at its placard before the results period ends (or lose it and half the deposit)",
            "Mark the entry as claimed in the Lottery tab",
            "Build the house: buy a permit or exterior from the housing merchant",
            "Enter the house once, so the Estates tab starts counting visits",
            "Name the estate and write a greeting on the placard",
            "Set who can enter, use the furniture and use the garden",
            "Plan the yard: garden patches, flowerpots and outdoor furnishings",
        ]),
        ("Didn't win", [
            "Collect your refund at the placard of the plot you entered",
            "Mark the refund as collected in the Lottery tab",
            "Look for another plot for the next entry period",
        ]),
        ("Moving out or relocating", [
            "Harvest every garden bed and flowerpot",
            "Put furnishings you want to keep into the storeroom or your inventory",
            "Take down outdoor furnishings",
            "Tell anyone who shares the estate or uses it",
            "Update the estate in the Estates tab (or mark it as no longer yours)",
        ]),
        ("Gardening round", [
            "Buy soil and seeds",
            "Plant every bed, and note it in the Garden tab",
            "Tend each crop every day (mark it in the Garden tab)",
            "Fertilize if you want (once an hour at most)",
            "Harvest when ready, then replant or clear the bed",
        ]),
        ("Keeping the house standing", [
            "Visit every estate you own regularly (the Estates tab counts the days)",
            "Check the in-game Timers window (Ctrl+U) for each character's estates",
            "Remind FC members that someone has to keep visiting the FC estate",
        ]),
    ];

    public static Checklist Create(string title, IEnumerable<string> items) => new() {
        Title = title,
        Items = items.Select(text => new ChecklistItem { Text = text }).ToList(),
    };
}
