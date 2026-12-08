using UnityEditor;
using UnityEngine;

// Netball > Economy > Simulate: plays the economy forward for a few kinds of player and prints the result to the Console.
// Run it after changing anything in EconomyTuning.
public static class EconomyMenu {
    [MenuItem("Netball/Economy/Simulate")]
    static void Simulate() {
        Debug.Log(EconomySimulation.Run());
    }
}
