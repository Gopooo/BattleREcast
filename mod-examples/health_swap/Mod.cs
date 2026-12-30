// Mod "Health Swap": a card with an effect that the game does not have, two Skylanders trade their health.
// An example of a new action for cards: see "Make a mod with code" in the README.
using System;
using System.Collections.Generic;

public static class Mod
{
    // The actions of the cards ("Damage", "Heal", "DrawCards"...) are in a list of the game: one more
    public static void Start()
    {
        ServerLogic.ScriptCommandParsers["SwapHealth"] = new ScriptCommandParser<SwapHealth>();
    }
}

// In a card: { "Action": "SwapHealth", "Args": { "Target": "ActivePlayerCharacter", "With": "DropTarget" } }
// The names of the arguments are those of the constructor.
public class SwapHealth : ScriptCommand
{
    readonly ITargetDef target, with;

    public SwapHealth(ITargetDef target, ITargetDef with)
    {
        this.target = target;
        this.with = with;
    }

    public override void Execute(ServerLogic serverLogic, ServerPlaySystem.Processor processor)
    {
        ServerLogic.ProcessActionParameters parameters = ActionParameters(processor);
        List<ServerAgent> one = target.GetTargets(serverLogic, parameters), other = with.GetTargets(serverLogic, parameters);
        if (one.Count == 0 || other.Count == 0) return;
        ServerAgent a = one[0], b = other[0];
        if (a == b || a.IsKnockedOut || b.IsKnockedOut) return;
        int forA = Math.Min(b.HpValue, a.MaxHpValue), forB = Math.Min(a.HpValue, b.MaxHpValue);      // never above the maximum health
        a.SetHpValue(forA, serverLogic, processor, parameters, false);
        b.SetHpValue(forB, serverLogic, processor, parameters, false);
    }
}
