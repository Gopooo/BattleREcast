// Portes pour les mods avec du code : presque toutes les fonctions du jeu commencent par demander ici si un mod les veut
// (portes.py ajoute cette question a la DLL). Sans mod qui s'en sert, "any" est faux et la fonction continue aussitot.
//
//   LocalDoors.On(typeof(ServerAgent), "ChangeHealth", Hit);          une fois, dans Start() du mod
//   static object Hit(object[] a)                                     a[0] : l'objet (sauf fonction statique), puis ses arguments
//   {
//       a[1] = (int)a[1] * 2;                                         change un argument
//       return LocalDoors.Go;                                         la fonction du jeu continue, avec ces arguments
//   }
//
// Rendre autre chose que Go remplace la fonction : c'est son resultat (null si elle n'en a pas).
// LocalDoors.Original(a) lance celle du jeu et rend son resultat, pour le changer ou faire quelque chose apres.
using System;
using System.Reflection;
using UnityEngine;

public static class LocalDoors
{
    public static bool any;                             // un mod se sert d'une porte
    public static object Go;                            // "la fonction du jeu continue"
    public static object[] back;                        // les arguments, relus juste apres Run
    static Converter<object[], object>[] table;         // numero de la fonction dans la DLL -> mods
    static MethodInfo[] method;
    static int[] failed;
    static int[] inside;                                // fonctions en cours de remplacement
    static int depth, skip;

    // Toutes les fonctions de ce nom dans cette classe. Renvoie leur nombre.
    public static int On(Type type, string name, Converter<object[], object> mod)
    {
        if (table == null)
        {
            Go = new object();
            table = new Converter<object[], object>[65536];
            method = new MethodInfo[65536];
            failed = new int[65536];
            inside = new int[256];
            skip = -1;
        }
        int found = 0;
        MethodInfo[] all = type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly);
        for (int i = 0; i < all.Length; i++)
        {
            if (all[i].Name != name) continue;
            if (!Has(all[i])) { Debug.LogError("MODCODE: no door in " + all[i]); continue; }
            int n = all[i].MetadataToken & 0xffff;
            table[n] = (Converter<object[], object>)Delegate.Combine(table[n], mod);
            method[n] = all[i];
            found++;
        }
        if (found == 0) Debug.LogError("MODCODE: " + type.Name + "::" + name + " not found, or without a door");
        else any = true;
        return found;
    }

    public static void Off(Type type, string name, Converter<object[], object> mod)
    {
        if (table == null) return;
        for (int i = 0; i < method.Length; i++)
            if (method[i] != null && method[i].Name == name && method[i].DeclaringType == type) table[i] = (Converter<object[], object>)Delegate.Remove(table[i], mod);
    }

    // Sa premiere instruction lit "any".
    static bool Has(MethodInfo m)
    {
        try
        {
            MethodBody body = m.GetMethodBody();
            byte[] code = body == null ? null : body.GetILAsByteArray();
            return code != null && code.Length > 5 && code[0] == 0x7e && BitConverter.ToInt32(code, 1) == typeof(LocalDoors).GetField("any").MetadataToken;
        }
        catch (Exception e) { Debug.LogException(e); return true; }         // au pire, on ne sait pas : la porte est posee quand meme
    }

    // Lance la fonction du jeu depuis le mod qui la remplace.
    public static object Original(object[] a)
    {
        int n = inside[depth - 1];
        MethodInfo m = method[n];
        int first = m.IsStatic ? 0 : 1;
        object[] with = new object[a.Length - first];
        Array.Copy(a, first, with, 0, with.Length);
        skip = n;
        try { return m.Invoke(first == 0 ? null : a[0], with); }
        catch (TargetInvocationException e) { throw e.InnerException; }
        finally { skip = -1; }
    }

    // --- Appeles par le jeu ---

    public static bool Open(int n)
    {
        if (table[n] == null) return false;
        if (skip != n) return true;
        skip = -1;
        return false;
    }

    public static object Run(object[] a, int n)
    {
        object answer = Go;
        Delegate[] mods = table[n].GetInvocationList();
        for (int i = 0; i < mods.Length && answer == Go; i++)
        {
            int before = depth;
            try
            {
                inside[depth] = n;
                depth = before + 1;
                answer = ((Converter<object[], object>)mods[i])(a);
            }
            catch (Exception e)
            {
                answer = Go;
                failed[n]++;
                Debug.LogError("MODCODE: " + method[n].DeclaringType.Name + "::" + method[n].Name + ": " + e);
                if (failed[n] >= 20) table[n] = null;
            }
            depth = before;
        }
        back = a;
        return answer;
    }
}
