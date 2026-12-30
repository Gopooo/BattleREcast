// Mod "Double damage": all damage is doubled, for both teams. An example of a door: a mod steps in before a function of the game.
using System;

public static class Mod
{
    public static void Start()
    {
        LocalDoors.On(typeof(ServerAgent), "ChangeHpValue", new Converter<object[], object>(Hit));
    }

    // ServerAgent.ChangeHpValue(int hpChange, ...): a[0] is the Skylander, a[1] its health lost (below 0) or won
    static object Hit(object[] a)
    {
        int change = (int)a[1];
        if (change < 0) a[1] = change * 2;
        return LocalDoors.Go;           // the function of the game goes on, with this number
    }
}
