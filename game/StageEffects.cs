// Effets des stages du joueur : mods/stages/<data>/effects.bin, a cote de stage.bin. Facultatif.
//   surfaces : lueurs, brumes et eau dont l'image defile ou clignote        particules : feu, etincelles, bulles, papillons...
// Tout est calcule ici, image par image, a partir des reglages d'origine : le jeu n'a pas les outils d'edition des particules.
// Une seule classe statique avec des tableaux : c'est ce que l'outil d'ajout sait mettre dans le jeu.
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

public static class LocalEffects
{
    static GameObject root;                                             // enleve avec le decor : tout s'arrete
    static bool dry;                                                    // essai hors du jeu : les calculs seulement
    static float clock, painted;
    static uint seed;

    // --- surfaces
    static int faces;
    static Material[] fm;
    static Transform[] ft;
    static Mesh[] fmesh;
    static float[][] ftint, fpivot, flin, fscroll, fmaskUv, fmaskMove, ftime;     // ftime : attente, duree, pause (-1 : une seule fois)
    static byte[][] fcolor, fmask;
    static Color32[][] fshow;
    static bool[] fface;
    static float[][] fanim;                                             // 30 nombres par animation : genre, 4 options, force, de, vers, 16 valeurs

    // --- particules : p[e] = 16 nombres par particule
    //     0 place, 3 vitesse, 6 age, 7 vie, 8 taille, 9 hauteur (-1 : pareil), 10 angles (z, x, y), 13 trois tirages au sort
    static int emitters;
    static float[][] ep, eset, e1, etime;
    static int[][] eint;
    static int[] ecount;
    static byte[][] estart, ecolor;
    static float[][] esize, evel, eforce, eturn, elimit, enoise, esheet, eburst, emv, emu;
    static int[][] emi;
    static Vector3[][] vert;
    static Vector2[][] tuv;
    static Color32[][] tint;
    static Mesh[] pmesh;
    static float[] debt;

    // --- Lecture ------------------------------------------------------------------------------

    static float[] Floats(BinaryReader r, int n) { float[] f = new float[n]; for (int i = 0; i < n; i++) f[i] = r.ReadSingle(); return f; }
    static float[] Maybe(BinaryReader r, int n) { return r.ReadByte() == 0 ? null : Floats(r, n); }

    // made : l'objet du decor ; add, blend : les deux facons de melanger du jeu. Sans effet ou en cas de probleme, le decor reste.
    public static void Load(GameObject made, string folder, Shader add, Shader blend)
    {
        root = null;
        string file = Path.Combine(folder, "effects.bin");
        if (!File.Exists(file)) return;
        dry = made == null;
        clock = painted = 0f;
        seed = 12345u;
        Dictionary<string, Texture2D> images = new Dictionary<string, Texture2D>();
        using (BinaryReader r = new BinaryReader(new MemoryStream(File.ReadAllBytes(file))))
        {
            if (r.ReadInt32() != 1) throw new Exception("STAGE: other effects version");
            Faces(r, made, folder, add, blend, images);
            Emitters(r, made, folder, add, blend, images);
        }
        for (int i = 0; i < 150; i++) Step(1f / 25f);                     // six secondes d'avance : le feu brule deja quand le combat commence
        root = made;
    }

    static Material Paint(GameObject o, string folder, string name, Shader shader, float[] t, bool repeat, int queue, Dictionary<string, Texture2D> images)
    {
        Texture2D image;
        string key = name + repeat;
        if (!images.TryGetValue(key, out image))
        {
            image = new Texture2D(2, 2, TextureFormat.ARGB32, true);
            image.LoadImage(File.ReadAllBytes(Path.Combine(folder, name + ".png")));
            image.wrapMode = repeat ? TextureWrapMode.Repeat : TextureWrapMode.Clamp;
            images[key] = image;
        }
        Material m = new Material(shader);
        m.mainTexture = image;
        Tint(m, new Color(t[0], t[1], t[2], t[3]));
        m.renderQueue = queue;                                          // derriere les effets du jeu
        MeshRenderer shown = o.AddComponent<MeshRenderer>();
        shown.sharedMaterial = m;
        shown.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        shown.receiveShadows = false;
        return m;
    }

    // Les deux shaders du jeu font le meme calcul, mais leur teinte n'a pas le meme nom.
    static void Tint(Material m, Color c) { m.SetColor(m.HasProperty("_TintColor") ? "_TintColor" : "_RGBA_MOD", c); }

    static void Faces(BinaryReader r, GameObject made, string folder, Shader add, Shader blend, Dictionary<string, Texture2D> images)
    {
        int n = faces = r.ReadInt32();
        fm = new Material[n]; ft = new Transform[n]; fmesh = new Mesh[n];
        ftint = new float[n][]; fpivot = new float[n][]; flin = new float[n][]; fscroll = new float[n][]; fmaskUv = new float[n][]; fmaskMove = new float[n][]; ftime = new float[n][];
        fcolor = new byte[n][]; fmask = new byte[n][]; fshow = new Color32[n][]; fface = new bool[n]; fanim = new float[n][];
        for (int i = 0; i < n; i++)
        {
            int mix = r.ReadByte();
            string image = r.ReadString();
            ftint[i] = Floats(r, 4); fpivot[i] = Floats(r, 3); flin[i] = Floats(r, 9); fscroll[i] = Floats(r, 2);
            fface[i] = r.ReadByte() != 0;
            int count = r.ReadInt32();
            Vector3[] v = new Vector3[count];
            Vector2[] uv = new Vector2[count];
            for (int j = 0; j < count; j++) v[j] = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            for (int j = 0; j < count; j++) uv[j] = new Vector2(r.ReadSingle(), r.ReadSingle());
            byte[] c = fcolor[i] = r.ReadBytes(count * 4);
            Color32[] colors = fshow[i] = new Color32[count];
            for (int j = 0; j < count; j++) colors[j] = new Color32(c[j * 4], c[j * 4 + 1], c[j * 4 + 2], c[j * 4 + 3]);
            int[] t = new int[r.ReadInt32()];
            for (int j = 0; j < t.Length; j++) t[j] = r.ReadInt32();
            if (r.ReadByte() != 0) { fmaskUv[i] = Floats(r, count * 2); fmaskMove[i] = Floats(r, 2); fmask[i] = r.ReadBytes(32 * 32 * 4); }
            int anims = r.ReadInt32();
            ftime[i] = Floats(r, 3);
            float[] a = fanim[i] = new float[anims * 30];
            for (int j = 0; j < anims; j++)
            {
                for (int k = 0; k < 5; k++) a[j * 30 + k] = r.ReadByte();
                for (int k = 5; k < 30; k++) a[j * 30 + k] = r.ReadSingle();
            }
            if (dry) continue;
            GameObject o = new GameObject("glow " + i);
            ft[i] = o.transform;
            ft[i].parent = made.transform;
            ft[i].localPosition = new Vector3(fpivot[i][0], fpivot[i][1], fpivot[i][2]);
            Mesh mesh = fmesh[i] = new Mesh();
            mesh.vertices = v;
            mesh.uv = uv;
            mesh.colors32 = colors;
            mesh.triangles = t;
            mesh.RecalculateBounds();
            o.AddComponent<MeshFilter>().sharedMesh = mesh;
            fm[i] = Paint(o, folder, image, mix == 0 ? add : blend, ftint[i], true, 2940, images);
        }
    }

    // eset : place 0, forme 3, vitesse 12, stage 21, rotation 30, rotation de la forme 39, decalage 48, taille 51,
    //        etirement 54, etirement par vitesse 55, echelle 56, duree 57, attente 58, rythme 59, debit 60, poids 61
    // e1 : vie, vitesse, taille, hauteur, angle z, x, y (mini, maxi) puis rayon 14, epaisseur 15, angle 16, longueur 17, arc 18
    // eint : genre d'affichage, en boucle, tourne avec son objet, maximum, forme, colonnes, lignes, une seule ligne, ligne, vitesse en monde, force en monde
    static void Emitters(BinaryReader r, GameObject made, string folder, Shader add, Shader blend, Dictionary<string, Texture2D> images)
    {
        int n = emitters = r.ReadInt32();
        ep = new float[n][]; eset = new float[n][]; e1 = new float[n][]; eint = new int[n][]; ecount = new int[n]; etime = new float[n][];
        estart = new byte[n][]; ecolor = new byte[n][]; esize = new float[n][]; evel = new float[n][]; eforce = new float[n][]; eturn = new float[n][];
        elimit = new float[n][]; enoise = new float[n][]; esheet = new float[n][]; eburst = new float[n][]; emv = new float[n][]; emu = new float[n][]; emi = new int[n][];
        vert = new Vector3[n][]; tuv = new Vector2[n][]; tint = new Color32[n][]; pmesh = new Mesh[n]; debt = new float[n];
        for (int i = 0; i < n; i++)
        {
            int mix = r.ReadByte();
            string image = r.ReadString();
            float[] shade = Floats(r, 4), s = new float[62];
            for (int k = 0; k < 54; k++) s[k] = r.ReadSingle();
            int[] q = eint[i] = new int[11];
            q[0] = r.ReadByte(); q[1] = r.ReadByte(); q[2] = r.ReadByte();
            for (int k = 54; k < 62; k++) s[k] = r.ReadSingle();
            eset[i] = s;
            q[3] = r.ReadInt32();
            int bursts = r.ReadInt32();
            eburst[i] = new float[bursts * 4];
            for (int k = 0; k < bursts; k++)
            {
                eburst[i][k * 4] = r.ReadSingle(); eburst[i][k * 4 + 1] = r.ReadSingle(); eburst[i][k * 4 + 2] = r.ReadInt32(); eburst[i][k * 4 + 3] = r.ReadSingle();
            }
            float[] f = e1[i] = new float[19];
            for (int k = 0; k < 14; k++) f[k] = r.ReadSingle();
            estart[i] = r.ReadBytes(8);
            q[4] = r.ReadInt32();
            for (int k = 14; k < 19; k++) f[k] = r.ReadSingle();
            ecolor[i] = r.ReadByte() == 0 ? null : r.ReadBytes(128);
            esize[i] = Maybe(r, 32);
            if (r.ReadByte() != 0) { q[9] = r.ReadByte(); evel[i] = Floats(r, 96); }
            if (r.ReadByte() != 0) { q[10] = r.ReadByte(); eforce[i] = Floats(r, 96); }
            eturn[i] = Maybe(r, 32);
            elimit[i] = Maybe(r, 2);
            enoise[i] = Maybe(r, 2);
            q[5] = q[6] = 1;
            if (r.ReadByte() != 0)
            {
                q[5] = r.ReadInt32(); q[6] = r.ReadInt32();
                float[] sheet = esheet[i] = new float[34];
                for (int k = 0; k < 32; k++) sheet[k] = r.ReadSingle();
                q[7] = r.ReadInt32(); q[8] = r.ReadInt32();
                sheet[32] = r.ReadSingle(); sheet[33] = r.ReadSingle();
            }
            int corners = 4;
            if (q[0] == 4)
            {
                corners = r.ReadInt32();
                emv[i] = Floats(r, corners * 3);
                emu[i] = Floats(r, corners * 2);
                emi[i] = new int[r.ReadInt32()];
                for (int k = 0; k < emi[i].Length; k++) emi[i][k] = r.ReadInt32();
                q[3] = Mathf.Min(q[3], r.ReadInt32());
            }
            etime[i] = new float[] { -s[58] };
            ep[i] = new float[q[3] * 16];
            vert[i] = new Vector3[q[3] * corners];
            tuv[i] = new Vector2[q[3] * corners];
            tint[i] = new Color32[q[3] * corners];
            int per = q[0] == 4 ? emi[i].Length : 6;
            int[] t = new int[q[3] * per];
            for (int k = 0; k < q[3]; k++)
                for (int j = 0; j < per; j++) t[k * per + j] = k * corners + (q[0] == 4 ? emi[i][j] : j < 3 ? j : j == 3 ? 0 : j - 2);
            if (dry) continue;
            GameObject o = new GameObject("particles " + i);
            o.transform.parent = made.transform;
            Mesh mesh = pmesh[i] = new Mesh();
            mesh.MarkDynamic();
            mesh.vertices = vert[i];
            mesh.uv = tuv[i];
            mesh.colors32 = tint[i];
            mesh.triangles = t;
            mesh.bounds = new Bounds(new Vector3(s[0], s[1], s[2]), new Vector3(300f, 300f, 300f));
            o.AddComponent<MeshFilter>().sharedMesh = mesh;
            Paint(o, folder, image, mix == 0 ? add : blend, shade, false, 2950, images);
        }
    }

    // --- Calculs ------------------------------------------------------------------------------

    static float Dice() { seed = seed * 1664525u + 1013904223u; return (seed >> 8) / 16777216f; }
    static float Between(float[] f, int at, float t) { return f[at] + (f[at + 1] - f[at]) * t; }

    // 16 valeurs mini puis 16 maxi, le long de la vie ; mix : tirage de cette particule
    static float Along(float[] f, int at, float t, float mix)
    {
        float x = Mathf.Clamp01(t) * 15f;
        int i = Mathf.Min(14, (int)x);
        x -= i;
        float a = f[at + i] + (f[at + i + 1] - f[at + i]) * x, b = f[at + 16 + i] + (f[at + 17 + i] - f[at + 16 + i]) * x;
        return a + (b - a) * mix;
    }

    // Matrice rangee par colonnes : colonne 0, colonne 1, colonne 2.
    static float Row(float[] m, int at, int row, float x, float y, float z) { return m[at + row] * x + m[at + 3 + row] * y + m[at + 6 + row] * z; }

    static void Born(int e, float late)
    {
        int[] q = eint[e];
        if (ecount[e] >= q[3]) return;
        float[] s = eset[e], f = e1[e], p = ep[e];
        int o = ecount[e]++ * 16;
        float x = 0f, y = 0f, z = 0f, dx = 0f, dy = 0f, dz = 1f, a = Dice() * f[18];
        int shape = q[4];
        float inner = 1f - f[15], far = f[14] * Mathf.Sqrt(inner * inner + (1f - inner * inner) * Dice());
        if (shape >= 0 && shape <= 3)                                  // boule, demi-boule
        {
            float h = shape < 2 ? Dice() * 2f - 1f : Dice(), w = Mathf.Sqrt(Mathf.Max(0f, 1f - h * h));
            dx = Mathf.Cos(a) * w; dy = Mathf.Sin(a) * w; dz = h;
            x = dx * far; y = dy * far; z = dz * far;
        }
        else if (shape == 4 || shape == 7 || shape == 8 || shape == 9)   // cone
        {
            float open = f[14] > 0.0001f ? f[16] * far / f[14] : f[16] * Dice(), w = Mathf.Sin(open), along = shape >= 8 ? Dice() * f[17] : 0f;
            dx = Mathf.Cos(a) * w; dy = Mathf.Sin(a) * w; dz = Mathf.Cos(open);
            x = Mathf.Cos(a) * far + dx * along; y = Mathf.Sin(a) * far + dy * along; z = dz * along;
        }
        else if (shape == 5 || shape == 15 || shape == 16)               // boite, et sa surface
        {
            x = Dice() - 0.5f; y = Dice() - 0.5f; z = Dice() - 0.5f;
            if (shape != 5)
            {
                int side = (int)(Dice() * 5.99f);
                float end = (side & 1) == 0 ? -0.5f : 0.5f;
                if (side < 2) x = end; else if (side < 4) y = end; else z = end;
            }
        }
        else if (shape == 10 || shape == 11)                             // cercle
        {
            if (shape == 11) far = f[14];
            dx = Mathf.Cos(a); dy = Mathf.Sin(a); dz = 0f;
            x = dx * far; y = dy * far;
        }
        else if (shape == 12) { x = (Dice() * 2f - 1f) * f[14]; dy = 1f; dz = 0f; }
        x *= s[51]; y *= s[52]; z *= s[53];
        float lx = Row(s, 39, 0, x, y, z) + s[48], ly = Row(s, 39, 1, x, y, z) + s[49], lz = Row(s, 39, 2, x, y, z) + s[50];
        float ax = Row(s, 39, 0, dx, dy, dz), ay = Row(s, 39, 1, dx, dy, dz), az = Row(s, 39, 2, dx, dy, dz), speed = Between(f, 2, Dice());
        for (int k = 0; k < 3; k++)
        {
            p[o + k] = s[k] + Row(s, 3, k, lx, ly, lz);
            p[o + 3 + k] = Row(s, 12, k, ax, ay, az) * speed;
        }
        p[o + 6] = late;
        p[o + 7] = Mathf.Max(0.02f, Between(f, 0, Dice()));
        p[o + 8] = Between(f, 4, Dice());
        p[o + 9] = f[6] < 0f ? -1f : Between(f, 6, Dice());
        p[o + 10] = Between(f, 8, Dice()); p[o + 11] = Between(f, 10, Dice()); p[o + 12] = Between(f, 12, Dice());
        p[o + 13] = Dice(); p[o + 14] = Dice(); p[o + 15] = Dice();
    }

    static void Step(float dt)
    {
        clock += dt;
        for (int e = 0; e < emitters; e++)
        {
            float[] s = eset[e], p = ep[e];
            int[] q = eint[e];
            float d = dt * s[59], before = etime[e][0], now = etime[e][0] = before + d, length = Mathf.Max(0.05f, s[57]);

            for (int i = ecount[e] - 1; i >= 0; i--)
            {
                int o = i * 16;
                p[o + 6] += d;
                float t = p[o + 6] / p[o + 7], mix = p[o + 13];
                if (t >= 1f)
                {
                    int last = --ecount[e] * 16;
                    if (last != o) for (int k = 0; k < 16; k++) p[o + k] = p[last + k];
                    continue;
                }
                if (eforce[e] != null)
                {
                    float x = Along(eforce[e], 0, t, mix), y = Along(eforce[e], 32, t, mix), z = Along(eforce[e], 64, t, mix);
                    int m = q[10] != 0 ? 21 : 12;
                    for (int k = 0; k < 3; k++) p[o + 3 + k] += Row(s, m, k, x, y, z) * d;
                }
                p[o + 4] -= s[61] * d;
                float vx = 0f, vy = 0f, vz = 0f, big = Mathf.Sqrt(s[21] * s[21] + s[22] * s[22] + s[23] * s[23]);
                if (evel[e] != null)
                {
                    float x = Along(evel[e], 0, t, mix), y = Along(evel[e], 32, t, p[o + 14]), z = Along(evel[e], 64, t, p[o + 15]);
                    int m = q[9] != 0 ? 21 : 12;
                    vx = Row(s, m, 0, x, y, z); vy = Row(s, m, 1, x, y, z); vz = Row(s, m, 2, x, y, z);
                }
                if (elimit[e] != null)
                {
                    float speed = Mathf.Sqrt(p[o + 3] * p[o + 3] + p[o + 4] * p[o + 4] + p[o + 5] * p[o + 5]), top = elimit[e][0] * big;
                    if (speed > top && speed > 0.0001f)
                    {
                        float keep = 1f + (top / speed - 1f) * (1f - Mathf.Pow(1f - Mathf.Min(0.999f, elimit[e][1]), d * 30f));
                        p[o + 3] *= keep; p[o + 4] *= keep; p[o + 5] *= keep;
                    }
                }
                if (enoise[e] != null)
                {
                    float w = clock * 1.3f, b = enoise[e][0] * big;
                    vx += b * Mathf.Sin(w + mix * 40f); vy += b * Mathf.Sin(w * 1.21f + p[o + 14] * 40f); vz += b * Mathf.Sin(w * 0.87f + p[o + 15] * 40f);
                }
                p[o] += (p[o + 3] + vx) * d; p[o + 1] += (p[o + 4] + vy) * d; p[o + 2] += (p[o + 5] + vz) * d;
                if (eturn[e] != null) p[o + 10] += Along(eturn[e], 0, t, p[o + 14]) * d;
            }

            if (now < 0f || q[1] == 0 && before > length) continue;
            debt[e] = Mathf.Min(debt[e] + s[60] * d, q[3]);
            while (debt[e] >= 1f) { debt[e] -= 1f; Born(e, 0f); }
            // les rafales, a leur heure dans chaque tour
            float from = before < 0f ? -0.0001f : q[1] != 0 ? before % length : before, to = from + d + (before < 0f ? before : 0f);
            float[] g = eburst[e];
            for (int b = 0; b < g.Length; b += 4)
                for (int c = 0; c < Mathf.Max(1f, g[b + 2]) && c < 50; c++)
                {
                    float when = g[b] + c * g[b + 3];
                    if (when > length) break;
                    if (when >= from && when < to || q[1] != 0 && when + length < to) for (int k = 0; k < g[b + 1]; k++) Born(e, 0f);
                }
        }
    }

    // Les particules vues par la camera : a droite, en haut, devant.
    static void Draw(int e, Vector3 right, Vector3 up, Vector3 front)
    {
        float[] s = eset[e], p = ep[e];
        int[] q = eint[e];
        int corners = q[0] == 4 ? emv[e].Length / 3 : 4, n = ecount[e];
        Vector3[] v = vert[e];
        Vector2[] uv = tuv[e];
        Color32[] colors = tint[e];
        byte[] first = estart[e], life = ecolor[e];
        for (int i = 0; i < n; i++)
        {
            int o = i * 16, w = i * corners;
            float t = p[o + 6] / p[o + 7], mix = p[o + 13], grow = (esize[e] == null ? 1f : Along(esize[e], 0, t, p[o + 14])) * s[56], x = p[o + 8] * grow, y = p[o + 9] < 0f ? x : p[o + 9] * grow;

            Color32 color = new Color32(255, 255, 255, 255);
            float at = Mathf.Clamp01(t) * 15f;
            int a = Mathf.Min(14, (int)at);
            at -= a;
            for (int k = 0; k < 4; k++)
            {
                float c = first[k] + (first[4 + k] - first[k]) * p[o + 15];
                if (life != null)
                {
                    float c0 = life[a * 4 + k] + (life[a * 4 + 4 + k] - life[a * 4 + k]) * at, c1 = life[64 + a * 4 + k] + (life[68 + a * 4 + k] - life[64 + a * 4 + k]) * at;
                    c *= (c0 + (c1 - c0) * mix) / 255f;
                }
                byte b = (byte)Mathf.Clamp(c, 0f, 255f);
                if (k == 0) color.r = b; else if (k == 1) color.g = b; else if (k == 2) color.b = b; else color.a = b;
            }

            float u0 = 0f, v0 = 0f, u1 = 1f, v1 = 1f;
            if (esheet[e] != null)
            {
                float[] sheet = esheet[e];
                int across = q[5], down = q[6], total = q[7] == 1 ? across : across * down;
                float frame = Along(sheet, 0, t, mix) + sheet[32] + (sheet[33] - sheet[32]) * p[o + 14];
                int f = (int)(frame * total * 0.99999f) % total;
                if (f < 0) f = 0;
                int line = q[7] == 1 ? (q[8] < 0 ? (int)(p[o + 15] * down * 0.999f) : q[8]) : f / across;
                u0 = (f % across) / (float)across; u1 = u0 + 1f / across;
                v1 = 1f - line / (float)down; v0 = v1 - 1f / down;
            }

            Vector3 place = new Vector3(p[o], p[o + 1], p[o + 2]), r = right, h = up;
            if (q[0] == 4 || q[2] != 0)
            {
                // orientee par son objet, puis par ses angles (z, x, y comme Unity)
                float cz = Mathf.Cos(p[o + 10]), sz = Mathf.Sin(p[o + 10]), cx = Mathf.Cos(p[o + 11]), sx = Mathf.Sin(p[o + 11]), cy = Mathf.Cos(p[o + 12]), sy = Mathf.Sin(p[o + 12]);
                r = Turn(s, cy * cz + sy * sx * sz, cx * sz, -sy * cz + cy * sx * sz);
                h = Turn(s, -cy * sz + sy * sx * cz, cx * cz, sy * sz + cy * sx * cz);
                if (q[0] == 4)
                {
                    Vector3 z = Turn(s, sy * cx, -sx, cy * cx);
                    float[] m = emv[e], c = emu[e];
                    for (int k = 0; k < corners; k++)
                    {
                        v[w + k] = place + r * (m[k * 3] * x) + h * (m[k * 3 + 1] * y) + z * (m[k * 3 + 2] * x);
                        uv[w + k] = new Vector2(u0 + (u1 - u0) * c[k * 2], v0 + (v1 - v0) * c[k * 2 + 1]);
                        colors[w + k] = color;
                    }
                    continue;
                }
            }
            else if (q[0] == 1)                                         // etiree dans le sens de sa course
            {
                float vx = p[o + 3], vy = p[o + 4], vz = p[o + 5];
                if (evel[e] != null)
                {
                    float ax = Along(evel[e], 0, t, mix), ay = Along(evel[e], 32, t, p[o + 14]), az = Along(evel[e], 64, t, p[o + 15]);
                    int m = q[9] != 0 ? 21 : 12;
                    vx += Row(s, m, 0, ax, ay, az); vy += Row(s, m, 1, ax, ay, az); vz += Row(s, m, 2, ax, ay, az);
                }
                Vector3 run = new Vector3(vx, vy, vz);
                float speed = run.magnitude;
                if (speed > 0.0001f)
                {
                    h = run * (1f / speed);
                    r = Vector3.Cross(h, front);
                    float flat = r.magnitude;
                    r = flat > 0.001f ? r * (1f / flat) : right;
                    y = y * s[54] + speed * s[55];
                    place -= h * (y * 0.5f);
                }
            }
            else
            {
                if (q[0] == 2) { r = new Vector3(1f, 0f, 0f); h = new Vector3(0f, 0f, 1f); }
                else if (q[0] == 3) h = new Vector3(0f, 1f, 0f);
                float c = Mathf.Cos(p[o + 10]), z = Mathf.Sin(p[o + 10]);
                Vector3 r2 = r * c - h * z;
                h = r * z + h * c;
                r = r2;
            }
            r *= x * 0.5f;
            h *= y * 0.5f;
            v[w] = place - r - h; v[w + 1] = place - r + h; v[w + 2] = place + r + h; v[w + 3] = place + r - h;
            uv[w] = new Vector2(u0, v0); uv[w + 1] = new Vector2(u0, v1); uv[w + 2] = new Vector2(u1, v1); uv[w + 3] = new Vector2(u1, v0);
            colors[w] = colors[w + 1] = colors[w + 2] = colors[w + 3] = color;
        }
        Vector3 none = new Vector3(s[0], s[1], s[2]);
        for (int i = n * corners; i < v.Length; i++) v[i] = none;       // places libres : invisibles
    }

    static Vector3 Turn(float[] s, float x, float y, float z) { return new Vector3(Row(s, 30, 0, x, y, z), Row(s, 30, 1, x, y, z), Row(s, 30, 2, x, y, z)); }

    // Couleur et place d'une surface animee, a cet instant. Rend le nombre d'etapes : tint (4), agrandissement (3), deplacement (3).
    static float[] Now(int i)
    {
        float[] a = fanim[i], c = ftint[i], r = new float[10], w = ftime[i];
        for (int q = 0; q < 7; q++) r[q] = q < 4 ? c[q] : 1f;
        if (a.Length == 0) return r;
        float t = clock - 6f - w[0], length = Mathf.Max(0.05f, w[1]);
        if (w[2] >= 0f) { t = t < 0f ? t : t % (length + w[2]); }
        float k = Mathf.Clamp01(t / length) * 15f;
        int n = Mathf.Min(14, (int)k);
        k -= n;
        for (int j = 0; j < a.Length; j += 30)
        {
            float v = a[j + 14 + n] + (a[j + 15 + n] - a[j + 14 + n]) * k;
            for (int x = 0; x < 4; x++)
            {
                if (a[j + 1 + x] == 0f) continue;
                if (a[j] == 4f) r[x] = c[x] * (a[j + 6 + x] + (a[j + 10 + x] - a[j + 6 + x]) * v);
                else if (x < 3 && a[j] == 3f) r[4 + x] = Mathf.Max(0f, 1f + v * a[j + 5]);
                else if (x < 3 && a[j] == 1f) r[7 + x] = v * a[j + 5];
            }
        }
        return r;
    }

    static void Mask(int i)
    {
        float[] uv = fmaskUv[i], move = fmaskMove[i];
        byte[] c = fcolor[i], m = fmask[i];
        Color32[] show = fshow[i];
        for (int k = 0; k < show.Length; k++)
        {
            float x = uv[k * 2] + move[0] * clock, y = uv[k * 2 + 1] + move[1] * clock;
            x = (x - Mathf.Floor(x)) * 32f; y = (y - Mathf.Floor(y)) * 32f;
            int x0 = (int)x & 31, y0 = (int)y & 31, x1 = x0 + 1 & 31, y1 = y0 + 1 & 31;
            float fx = x - (int)x, fy = y - (int)y;
            byte[] four = new byte[4];
            for (int z = 0; z < 4; z++)
            {
                float a = m[(y0 * 32 + x0) * 4 + z], b = m[(y0 * 32 + x1) * 4 + z], d = m[(y1 * 32 + x0) * 4 + z], e = m[(y1 * 32 + x1) * 4 + z];
                a += (b - a) * fx; d += (e - d) * fx;
                four[z] = (byte)(c[k * 4 + z] * (a + (d - a) * fy) / 255f);
            }
            show[k] = new Color32(four[0], four[1], four[2], four[3]);
        }
    }

    // Une fois par image. eye : la camera libre, si elle est ouverte.
    public static void Stop() { root = null; }

    public static void Tick(Camera eye)
    {
        if (root == null) return;
        try
        {
            if (eye == null) eye = Camera.main;
            if (eye == null) return;
            float dt = Mathf.Min(0.1f, Time.deltaTime);
            Step(dt);
            Transform t = eye.transform;
            Vector3 right = t.right, up = t.up, front = t.forward;
            for (int e = 0; e < emitters; e++)
            {
                Draw(e, right, up, front);
                pmesh[e].vertices = vert[e];
                pmesh[e].uv = tuv[e];
                pmesh[e].colors32 = tint[e];
            }
            bool repaint = clock - painted > 0.05f;
            if (repaint) painted = clock;
            for (int i = 0; i < faces; i++)
            {
                if (fscroll[i][0] != 0f || fscroll[i][1] != 0f)
                {
                    float x = fscroll[i][0] * clock, y = fscroll[i][1] * clock;
                    fm[i].mainTextureOffset = new Vector2(x - Mathf.Floor(x), y - Mathf.Floor(y));
                }
                if (fface[i]) ft[i].rotation = t.rotation;
                if (repaint && fmask[i] != null) { Mask(i); fmesh[i].colors32 = fshow[i]; }
                if (fanim[i].Length == 0) continue;
                float[] now = Now(i), m = flin[i], p = fpivot[i];
                Tint(fm[i], new Color(now[0], now[1], now[2], now[3]));
                ft[i].localScale = new Vector3(now[4], now[5], now[6]);
                ft[i].localPosition = new Vector3(p[0] + Row(m, 0, 0, now[7], now[8], now[9]), p[1] + Row(m, 0, 1, now[7], now[8], now[9]), p[2] + Row(m, 0, 2, now[7], now[8], now[9]));
            }
        }
        catch (Exception e) { root = null; Debug.LogException(e); }       // les effets s'arretent, le combat continue
    }
}
