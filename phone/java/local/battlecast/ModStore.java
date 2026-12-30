package local.battlecast;

import java.io.BufferedReader;
import java.io.File;
import java.io.FileInputStream;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.InputStreamReader;
import java.io.OutputStream;
import java.io.OutputStreamWriter;
import java.io.Writer;
import java.util.ArrayList;
import java.util.Collections;
import java.util.Comparator;
import java.util.Enumeration;
import java.util.HashMap;
import java.util.LinkedHashSet;
import java.util.List;
import java.util.Locale;
import java.util.Map;
import java.util.Set;
import java.util.TreeSet;
import java.util.zip.ZipEntry;
import java.util.zip.ZipFile;

/**
 * Les mods du joueur. Le jeu ne connaît qu'un dossier, "mods". Chaque mod garde ici la liste de ses fichiers
 * (mods_store/<id>/files.txt) : un mod actif a ses fichiers dans "mods", un mod coupé les a dans mods_store/<id>/files.
 * Rien n'est copié deux fois, tout se fait en renommant. Quand deux mods ont le même fichier, le dernier activé gagne ;
 * celui de l'autre attend et revient tout seul. Ce que le joueur a mis à la main dans "mods" n'est jamais perdu.
 * "mods_off" : tous les mods sont coupés d'un coup, le jeu est celui d'origine.
 */
final class ModStore {
    static final String[] FOLDERS = {"cards", "battlemode", "sounds", "music", "stages", "realms", "code"};
    private static final String[] TYPES = {"txt", "json", "card", "buff", "csv", "png", "jpg", "wav", "ogg", "mp3", "slq", "shq", "sab", "unity3d", "bin"};
    private static final int MOST_FILES = 20000;
    private static final long BIGGEST = 4L << 30;
    private static final String BY_HAND = "_by_hand";

    static final class Mod {
        String id, name, author = "", version = "", about = "";
        boolean on;
        long order;
        final List<String> files = new ArrayList<String>();
    }

    interface Progress {
        void at(int permille);
    }

    /** Problème expliqué au joueur. */
    static final class Refused extends IOException {
        Refused(String why) {
            super(why);
        }
    }

    private final File root, store;

    ModStore(File root) {
        this.root = root;
        store = new File(root, "mods_store");
    }

    private File onFolder() { return new File(root, "mods"); }
    private File offFolder() { return new File(root, "mods_off"); }
    private File live() { return offFolder().isDirectory() ? offFolder() : onFolder(); }
    private File parked(String id, String file) { return new File(store, id + "/files/" + file); }

    // --- Tout couper --------------------------------------------------------------------

    boolean allOn() { return !offFolder().isDirectory(); }

    void setAll(boolean on) throws IOException {
        if (on == allOn()) return;
        File from = on ? offFolder() : onFolder(), to = on ? onFolder() : offFolder();
        if (on && to.exists()) {                        // un dossier "mods" recréé entre-temps : ses fichiers passent devant
            merge(to, from);
            remove(to);
        }
        if (!from.isDirectory() && !from.mkdirs()) throw new IOException("cannot create " + from);
        if (!from.renameTo(to)) throw new IOException("cannot rename " + from);
    }

    private static void merge(File from, File to) throws IOException {
        File[] all = from.listFiles();
        if (all == null) return;
        for (File one : all) {
            File target = new File(to, one.getName());
            if (one.isDirectory()) merge(one, target);
            else move(one, target);
        }
    }

    // --- Liste --------------------------------------------------------------------------

    List<Mod> list() {
        List<Mod> mods = new ArrayList<Mod>();
        File[] all = store.listFiles();
        if (all != null) for (File folder : all) {
            Mod mod = load(folder.getName());
            if (mod != null) mods.add(mod);
        }
        Collections.sort(mods, new Comparator<Mod>() {
            @Override public int compare(Mod a, Mod b) {
                return a.name.compareToIgnoreCase(b.name);
            }
        });
        return mods;
    }

    private Mod load(String id) {
        File folder = new File(store, id);
        if (id.equals(BY_HAND) || !new File(folder, "files.txt").isFile()) return null;
        try {
            Map<String, String> info = info(new FileInputStream(new File(folder, "info.txt")));
            Mod mod = new Mod();
            mod.id = id;
            mod.name = value(info, "name", id);
            mod.author = value(info, "author", "");
            mod.version = value(info, "version", "");
            mod.about = value(info, "about", "");
            mod.on = "1".equals(info.get("on"));
            mod.order = Long.parseLong(value(info, "order", "0"));
            mod.files.addAll(lines(new FileInputStream(new File(folder, "files.txt"))));
            return mod;
        } catch (IOException e) {
            return null;
        } catch (NumberFormatException e) {
            return null;
        }
    }

    private void save(Mod mod) throws IOException {
        write(new File(store, mod.id + "/info.txt"), "name=" + mod.name + "\nauthor=" + mod.author + "\nversion=" + mod.version
                + "\nabout=" + mod.about + "\non=" + (mod.on ? "1" : "0") + "\norder=" + mod.order + "\n");
    }

    /** Fichiers mis à la main dans le dossier, qui n'appartiennent à aucun mod. */
    int byHand() {
        Set<String> known = new java.util.HashSet<String>();
        for (Mod mod : list()) if (mod.on) known.addAll(mod.files);
        int count = 0;
        for (String folder : FOLDERS) count += count(new File(live(), folder), folder, known);
        return count;
    }

    private static int count(File folder, String path, Set<String> known) {
        File[] all = folder.listFiles();
        if (all == null) return 0;
        int n = 0;
        for (File one : all) {
            String name = path + "/" + one.getName();
            if (one.isDirectory()) n += count(one, name, known);
            else if (!known.contains(name) && allowed(name) && !name.endsWith("/log.txt")) n++;
        }
        return n;
    }

    private File file(Mod mod, String file) {
        File waiting = parked(mod.id, file);
        return waiting.isFile() ? waiting : new File(live(), file);
    }

    /** Ce que montre l'écran : une image du mod (ou null) et son élément. */
    static final class Look {
        File picture;
        String element = "";
    }

    Look look(Mod mod) {
        Look look = new Look();
        File own = new File(store, mod.id + "/mod.png");
        if (own.isFile()) look.picture = own;
        Set<String> files = new java.util.HashSet<String>(mod.files);
        String sheet = null, image = null, card = null, stage = null;
        for (String file : mod.files) {
            String[] part = file.split("/");
            if (part.length == 2 && part[0].equals("cards") && file.endsWith(".txt") && sheet == null) sheet = file;
            if (part.length == 2 && part[0].equals("cards") && file.endsWith(".card") && card == null) card = file;
            if (in(file, "stages", ".txt") && stage == null) stage = file;
            if (image == null && (part.length == 2 && part[0].equals("stages") && file.endsWith(".jpg") || part.length == 3 && part[0].equals("realms") && part[2].equals("banner.png"))) image = file;
        }
        try {
            if (sheet != null) {
                Map<String, String> info = info(new FileInputStream(file(mod, sheet)));
                look.element = value(info, "look", value(info, "element", "")).toUpperCase(Locale.ROOT);
                String picture = "cards/" + value(info, "picture", plain(sheet));
                for (String end : new String[] {".png", "_power.png", "_deck.png"}) if (image == null && files.contains(picture + end)) image = picture + end;
                File elsewhere = new File(live(), picture + ".png");          // image partagée avec un autre mod
                if (image == null && look.picture == null && elsewhere.isFile()) look.picture = elsewhere;
            }
            if (card != null && sheet == null) look.element = field(text(file(mod, card)), "Element").toUpperCase(Locale.ROOT);
            if (stage != null && sheet == null) look.element = value(info(new FileInputStream(file(mod, stage))), "base", "").toUpperCase(Locale.ROOT);
            if (image == null && card != null) for (String file : mod.files) if (image == null && file.startsWith("cards/") && file.endsWith(".png")) image = file;
        } catch (IOException e) {
            // sans image
        }
        if (look.picture == null && image != null) look.picture = file(mod, image);
        return look;
    }

    static final String[] KINDS = {"SKYLANDERS", "SINGLE CARDS", "STAGES", "MUSIC", "REALMS", "GAME CHANGES", "OTHER FILES"};

    /** Ce mod contient du code, qui peut tout faire dans le jeu : jamais activé sans prévenir. */
    static boolean hasCode(Mod mod) {
        for (String file : mod.files) if (in(file.toLowerCase(Locale.ROOT), "code", ".dll")) return true;
        return false;
    }

    static int kind(Mod mod) {
        if (hasCode(mod)) return 5;
        String what = contents(mod);
        return what.contains("character") ? 0 : what.contains("realm") ? 4 : what.contains("stage") ? 2 : what.contains("music") ? 3 : what.contains("card") ? 1 : 6;
    }

    /** "2 characters, 12 cards, 1 stage" */
    static String contents(Mod mod) {
        int characters = 0, cards = 0, stages = 0, music = 0;
        Set<String> realms = new TreeSet<String>();
        for (String file : mod.files) {
            String name = file.toLowerCase(Locale.ROOT);
            String[] part = name.split("/");
            if (part.length == 2 && part[0].equals("cards") && name.endsWith(".txt")) characters++;
            if (part.length == 2 && part[0].equals("cards") && name.endsWith(".card")) cards++;
            if (part.length == 2 && part[0].equals("stages") && name.endsWith(".txt")) stages++;
            if (part.length == 2 && part[0].equals("music") && name.endsWith(".ogg")) music++;
            if (part.length > 2 && part[0].equals("realms")) realms.add(part[1]);
        }
        StringBuilder text = new StringBuilder();
        add(text, characters, "character");
        add(text, cards, "card");
        add(text, stages, "stage");
        add(text, realms.size(), "realm");
        add(text, music, "music track");
        if (hasCode(mod)) text.append(text.length() > 0 ? ", " : "").append("code");
        if (text.length() == 0) add(text, mod.files.size(), "file");
        return text.toString();
    }

    private static void add(StringBuilder text, int count, String what) {
        if (count > 0) text.append(text.length() > 0 ? ", " : "").append(count).append(' ').append(what).append(count > 1 ? "s" : "");
    }

    /** Noms des autres mods actifs qui ont un fichier en commun. */
    List<String> shares(Mod mod, List<Mod> all) {
        Set<String> mine = new java.util.HashSet<String>(mod.files), names = new LinkedHashSet<String>();
        if (mod.on) for (Mod other : all) {
            if (other.on && !other.id.equals(mod.id)) for (String file : other.files) if (mine.contains(file)) {
                names.add(other.name);
                break;
            }
        }
        return new ArrayList<String>(names);
    }

    // --- Ranger ce qui a été copié à la main ------------------------------------------------

    /**
     * Fait un mod de chaque personnage, stage, carte et royaume, et un pour les musiques.
     * Aucun fichier ne bouge : seules les listes sont écrites. Renvoie le nombre de mods faits.
     */
    int sort() throws IOException {
        Set<String> known = new java.util.HashSet<String>(), left = new TreeSet<String>();
        List<Mod> all = list();
        Set<String> ids = new java.util.HashSet<String>();
        long order = 0;
        for (Mod mod : all) {
            if (mod.on) known.addAll(mod.files);
            ids.add(mod.id);
            order = Math.max(order, mod.order);
        }
        for (String folder : FOLDERS) gather(new File(live(), folder), folder, known, left);
        int count = 0;
        for (Map.Entry<String, Set<String>> one : group(left, null).entrySet()) {
            Mod mod = part(one, ids);
            mod.on = true;
            mod.order = ++order;
            create(mod);
            count++;
        }
        return count;
    }

    /** Un mod qui tient plusieurs personnages, stages ou cartes devient un mod pour chacun. Renvoie ce qu'il est devenu. */
    private List<Mod> split(Mod mod, boolean replace) throws IOException {
        List<Mod> parts = new ArrayList<Mod>();
        Map<String, Set<String>> groups = units(mod) < 2 ? null : group(new TreeSet<String>(mod.files), mod);
        if (groups == null || groups.size() < 2) {
            parts.add(mod);
            return parts;
        }
        File place = new File(store, mod.id), apart = new File(store, "_split");
        remove(apart);
        if (!place.renameTo(apart)) throw new IOException("cannot rename " + place);
        mod.id = "_split";
        Set<String> ids = new java.util.HashSet<String>();
        if (!replace) for (Mod other : list()) ids.add(other.id);
        for (Map.Entry<String, Set<String>> one : groups.entrySet()) {
            Mod part = part(one, ids);
            if (part.about.length() == 0) part.about = "From " + mod.name;
            Mod old = replace ? load(part.id) : null;
            if (old != null) delete(old);
            part.author = mod.author;
            part.version = mod.version;
            part.on = mod.on;
            part.order = mod.order;
            for (String file : part.files) {
                File waiting = parked(mod.id, file);
                if (waiting.isFile()) move(waiting, parked(part.id, file));
            }
            create(part);
            parts.add(part);
        }
        remove(apart);
        return parts;
    }

    /** Sépare ce qui a été ajouté ou rangé en un bloc par une version d'avant. */
    boolean toSplit() {
        for (Mod mod : list()) if (units(mod) > 1) return true;
        return false;
    }

    void splitAll() throws IOException {
        for (Mod mod : list()) if (units(mod) > 1) split(mod, false);
    }

    private static Mod part(Map.Entry<String, Set<String>> one, Set<String> ids) {
        Mod mod = new Mod();
        mod.files.addAll(one.getValue());
        String name = one.getKey().substring(one.getKey().charAt(0) < 3 ? 1 : 0), base = id(name, mod);
        mod.name = name;
        mod.id = base;
        for (int i = 2; !ids.add(mod.id); i++) {
            mod.id = base + "-" + i;
            mod.name = name + " " + i;
        }
        mod.about = one.getKey().endsWith(SHARED) ? "Used by several mods: keep it on." : "";
        return mod;
    }

    private void create(Mod mod) throws IOException {
        StringBuilder names = new StringBuilder();
        for (String file : mod.files) names.append(file).append('\n');
        save(mod);
        write(new File(store, mod.id + "/files.txt"), names.toString());           // en dernier : sans elle, le mod n'existe pas
    }

    private static final String SHARED = "Shared files";

    private static boolean in(String file, String folder, String type) {
        return file.startsWith(folder + "/") && file.endsWith(type) && file.indexOf('/', folder.length() + 1) < 0;
    }

    /** Personnages, stages, cartes et royaumes de ce mod. */
    private static int units(Mod mod) {
        Set<String> realms = new java.util.HashSet<String>();
        int count = 0;
        for (String file : mod.files) {
            if (in(file, "cards", ".txt") || in(file, "cards", ".card") || in(file, "stages", ".txt")) count++;
            if (file.startsWith("realms/") && file.indexOf('/', 7) > 0) realms.add(file.substring(7, file.indexOf('/', 7)));
        }
        return count + realms.size();
    }

    /** Range ces fichiers par nom de mod. Ils sont lus dans "from", ou dans le dossier du jeu si c'est null. */
    private Map<String, Set<String>> group(Set<String> left, Mod from) throws IOException {
        Map<String, Set<String>> made = new java.util.LinkedHashMap<String, Set<String>>();
        Set<String> buffs = new TreeSet<String>();
        for (String file : left) if (in(file, "cards", ".buff")) buffs.add(file);
        for (String file : left) {
            Set<String> mine = null;
            String name = "";
            if (in(file, "cards", ".txt")) {
                Map<String, String> card = info(new FileInputStream(at(from, file)));
                if (!card.containsKey("copy") || !card.containsKey("id")) continue;
                mine = character(file, card, left, from);
                name = title(value(card, "name", plain(file)));
            } else if (in(file, "stages", ".txt")) {
                Map<String, String> sheet = info(new FileInputStream(at(from, file)));
                String data = "stages/" + value(sheet, "data", plain(file)) + "/", start = "stages/" + plain(file) + ".";
                mine = new TreeSet<String>();
                for (String one : left) if (one.startsWith(data) || one.startsWith(start)) mine.add(one);
                name = title(value(sheet, "name", plain(file)));
            } else if (in(file, "cards", ".card")) {
                String words = text(at(from, file));
                mine = new TreeSet<String>();
                mine.add(file);
                for (String one : left) if (in(one, "cards", ".png") && words.contains("\"" + plain(one) + "\"")) mine.add(one);
                for (String buff : buffs) {
                    String key = field(text(at(from, buff)), "id");
                    if (plain(buff).startsWith(plain(file)) || key.length() > 0 && words.contains("\"" + key + "\"")) mine.add(buff);
                }
                name = title(value(java.util.Collections.singletonMap("t", field(words, "Title")), "t", plain(file)));
            }
            if (mine == null) continue;
            // une carte ou un stage peut porter le nom d'un personnage
            name = (in(file, "cards", ".card") ? "\1" : in(file, "stages", ".txt") ? "\2" : "") + name;
            if (made.containsKey(name)) name += " (" + plain(file) + ")";
            made.put(name, mine);
        }
        Map<String, Integer> users = new HashMap<String, Integer>();
        for (Set<String> mine : made.values()) for (String one : mine) users.put(one, users.containsKey(one) ? users.get(one) + 1 : 1);
        Set<String> shared = new TreeSet<String>(), music = new TreeSet<String>(), code = new TreeSet<String>(), other = new TreeSet<String>();
        for (Set<String> mine : made.values()) for (java.util.Iterator<String> i = mine.iterator(); i.hasNext(); ) {
            String one = i.next();
            if (users.get(one) < 2) continue;
            shared.add(one);
            i.remove();
        }
        for (String file : left) {
            if (users.containsKey(file)) continue;
            String[] part = file.split("/");
            if (part[0].equals("music")) music.add(file);
            else if (part[0].equals("code")) code.add(file);
            else if (part[0].equals("realms") && part.length > 2) {
                File words = at(from, "realms/" + part[1] + "/texts.json");
                java.util.regex.Matcher island = java.util.regex.Pattern.compile("\"island_[^\"]*\"\\s*:\\s*\"([^\"\\\\]+)\"").matcher(words.isFile() ? text(words) : "");
                String name = title(island.find() ? island.group(1) : part[1]);
                if (!made.containsKey(name)) made.put(name, new TreeSet<String>());
                made.get(name).add(file);
            } else if (part.length > 1 && !file.endsWith("/log.txt")) other.add(file);
        }
        String start = from == null ? "" : from.name + " - ";
        if (from != null) {                                 // d'un mod ajouté : on ne sait pas à quoi le reste sert
            shared.addAll(other);
            other.clear();
        }
        put(made, start + "Music", music);
        put(made, start + "Code", code);
        put(made, start + SHARED, shared);
        put(made, start + "Other files", other);
        for (java.util.Iterator<Set<String>> i = made.values().iterator(); i.hasNext(); ) if (i.next().isEmpty()) i.remove();
        return made;
    }

    private File at(Mod from, String file) {
        return from == null ? new File(live(), file) : file(from, file);
    }

    /** "Title": "AIR STRIKE" -> AIR STRIKE */
    private static String field(String json, String name) {
        java.util.regex.Matcher found = java.util.regex.Pattern.compile("\"" + name + "\"\\s*:\\s*\"([^\"\\\\]*)\"").matcher(json);
        return found.find() ? found.group(1) : "";
    }

    private static void put(Map<String, Set<String>> made, String name, Set<String> files) {
        if (!files.isEmpty()) made.put(made.containsKey(name) ? name + " (files)" : name, files);
    }

    private static void gather(File folder, String path, Set<String> known, Set<String> left) {
        File[] all = folder.listFiles();
        if (all == null) return;
        for (File one : all) {
            String name = path + "/" + one.getName();
            if (one.isDirectory()) gather(one, name, known, left);
            else if (!known.contains(name) && allowed(name)) left.add(name);
        }
    }

    /** Tout ce que nomme la fiche d'un personnage : attaques, effets, images, modèle, sons. */
    private Set<String> character(String file, Map<String, String> card, Set<String> left, Mod from) throws IOException {
        Set<String> mine = new TreeSet<String>();
        mine.add(file);
        StringBuilder words = new StringBuilder();
        for (String key : new String[] {"basic", "special", "cards", "buffs"}) for (String one : value(card, key, "").split(",")) {
            String name = "cards/" + one.trim();
            if (!left.contains(name) || !mine.add(name)) continue;
            words.append(text(at(from, name)));
        }
        String picture = value(card, "picture", plain(file)), look = value(card, "look", ""), voice = value(card, "voice", "");
        String model = "battlemode/characters/" + value(card, "file", "").toLowerCase(Locale.ROOT) + ".slq", json = words.toString();
        for (String one : left) {
            if (one.startsWith("cards/") && one.endsWith(".png")) {
                String name = plain(one);
                if (name.equals(picture) || name.startsWith(picture + "_") || look.length() > 0 && name.startsWith(look + "_") || json.contains("\"" + name + "\"")) mine.add(one);
            } else if (one.equalsIgnoreCase(model)) mine.add(one);
            else if (voice.length() > 0 && one.startsWith("sounds/" + voice + "/")) mine.add(one);
            else if (one.startsWith("sounds/") && json.contains("\"mods/" + one.substring(7, one.lastIndexOf('.')) + "\"")) mine.add(one);
            else if (one.startsWith("battlemode/characters/") && json.contains("\"mods/" + plain(one) + "/")) mine.add(one);
        }
        return mine;
    }

    private static String plain(String file) {
        String name = file.substring(file.lastIndexOf('/') + 1);
        return name.indexOf('.') > 0 ? name.substring(0, name.lastIndexOf('.')) : name;
    }

    /** "FREEZE BLADE" -> "Freeze Blade" */
    private static String title(String name) {
        if (!name.equals(name.toUpperCase(Locale.ROOT))) return name;
        StringBuilder text = new StringBuilder();
        for (int i = 0; i < name.length(); i++)
            text.append(i > 0 && Character.isLetter(name.charAt(i - 1)) ? Character.toLowerCase(name.charAt(i)) : name.charAt(i));
        return text.toString();
    }

    private static String text(File file) throws IOException {
        StringBuilder text = new StringBuilder();
        for (String line : lines(new FileInputStream(file))) text.append(line).append('\n');
        return text.toString();
    }

    // --- Activer, couper, supprimer -----------------------------------------------------

    void set(Mod mod, boolean on) throws IOException {
        List<Mod> all = list();
        for (int i = 0; i < all.size(); i++) if (all.get(i).id.equals(mod.id)) all.set(i, mod);
        set(mod, on, all);
        if (!on) empty(live());
    }

    /** Ces mods-là, un par un : contrairement à setAll, le choix de chacun change. */
    void setEach(List<Mod> all, List<Mod> some, boolean on, Progress progress) throws IOException {
        for (int i = 0; i < some.size(); i++) {
            if (some.get(i).on != on) set(some.get(i), on, all);
            if (progress != null) progress.at((i + 1) * 1000 / some.size());
        }
        if (!on) empty(live());
    }

    private void set(Mod mod, boolean on, List<Mod> all) throws IOException {
        if (on) {
            for (String file : mod.files) {
                File mine = parked(mod.id, file), target = new File(live(), file);
                if (!mine.isFile()) continue;
                if (target.isFile()) {
                    Mod owner = owner(file, mod, all);
                    if (owner != null) move(target, parked(owner.id, file));
                    else if (same(target, mine)) target.delete();           // le même, copié à la main avant : il devient celui du mod
                    else move(target, parked(BY_HAND, file));
                }
                move(mine, target);
            }
            long last = 0;
            for (Mod other : all) last = Math.max(last, other.order);
            mod.order = last + 1;
            mod.on = true;
            save(mod);
            return;
        }
        mod.on = false;
        save(mod);
        for (String file : mod.files) {
            File target = new File(live(), file), mine = parked(mod.id, file);
            if (mine.isFile()) continue;                                    // un autre mod avait pris sa place
            if (target.isFile()) move(target, mine);
            Mod next = null;
            for (Mod other : all)
                if (other.on && !other.id.equals(mod.id) && parked(other.id, file).isFile() && (next == null || other.order > next.order)) next = other;
            File back = parked(next != null ? next.id : BY_HAND, file);
            if (back.isFile()) move(back, target);
        }
    }

    /** Le mod actif dont le fichier est en place. */
    private Mod owner(String file, Mod except, List<Mod> all) {
        for (Mod other : all)
            if (other.on && !other.id.equals(except.id) && !parked(other.id, file).isFile() && other.files.contains(file)) return other;
        return null;
    }

    void delete(Mod mod) throws IOException {
        if (mod.on) set(mod, false);
        remove(new File(store, mod.id));
    }

    // --- Ajouter ------------------------------------------------------------------------

    /** Installe un .zip et l'active, en un mod par personnage, stage ou carte. Le même mod (même nom) est remplacé. */
    List<Mod> install(File file, String fileName, Progress progress) throws IOException {
        ZipFile zip;
        try {
            zip = new ZipFile(file);
        } catch (IOException e) {
            throw new Refused("This file is not a .zip, or its download is not complete.");
        } catch (IllegalArgumentException e) {
            throw new Refused("This .zip has file names that cannot be read. Make it again with plain letters.");
        }
        File fresh = new File(store, "_new");
        try {
            remove(fresh);
            String prefix = null;
            boolean zips = false, any = false;
            for (Enumeration<? extends ZipEntry> e = zip.entries(); e.hasMoreElements(); ) {
                String name = e.nextElement().getName().replace('\\', '/');
                any = true;
                if (name.toLowerCase(Locale.ROOT).endsWith(".zip")) zips = true;
                String before = before(name);
                if (before != null && (prefix == null || before.length() < prefix.length())) prefix = before;
            }
            if (prefix == null) throw new Refused(!any ? "This .zip is empty."
                    : zips ? "This .zip holds other .zip files. Unzip it, then add the ones inside."
                    : "This is not a mod for this game: none of the folders " + join(FOLDERS) + " is inside.");
            Mod mod = new Mod();
            ZipEntry about = null, picture = null;
            Set<String> seen = new java.util.HashSet<String>();
            List<ZipEntry> take = new ArrayList<ZipEntry>();
            long total = 0;
            for (Enumeration<? extends ZipEntry> e = zip.entries(); e.hasMoreElements(); ) {
                ZipEntry entry = e.nextElement();
                String name = entry.getName().replace('\\', '/');
                if (entry.isDirectory() || !name.startsWith(prefix)) continue;
                name = name.substring(prefix.length());
                if (name.equalsIgnoreCase("mod.txt")) about = entry;
                if (name.equalsIgnoreCase("mod.png") && entry.getSize() < 10 << 20) picture = entry;
                if (!allowed(name)) continue;
                if (!seen.add(name.toLowerCase(Locale.ROOT))) throw new Refused("This .zip holds the same file twice: " + name);
                mod.files.add(name);
                take.add(entry);
                total += Math.max(entry.getSize(), 0);
            }
            if (take.isEmpty()) throw new Refused("There is no file for the game in this .zip.");
            if (take.size() > MOST_FILES || total > BIGGEST) throw new Refused("This mod is too big.");
            if (!fresh.mkdirs()) throw new IOException("cannot create " + fresh);
            if (fresh.getUsableSpace() < total + (20L << 20)) throw new Refused("Not enough free space: " + (total >> 20) + " MB needed.");
            Map<String, String> info = about == null ? new HashMap<String, String>() : info(zip.getInputStream(about));
            String plain = fileName == null ? "" : fileName.replaceAll("(?i)\\.zip$", "").replaceAll("\\s*\\(\\d+\\)$", "").replace('_', ' ').trim();
            mod.name = value(info, "name", plain.length() > 0 ? plain : "Mod");
            mod.author = value(info, "author", "");
            mod.version = value(info, "version", "");
            mod.about = value(info, "about", "");
            mod.id = id(mod.name, mod);
            byte[] buffer = new byte[1 << 16];
            long done = 0;
            int shown = -1;
            for (int i = 0; i < take.size(); i++) {
                File target = new File(fresh, "files/" + mod.files.get(i));
                folder(target.getParentFile());
                InputStream in = zip.getInputStream(take.get(i));
                try {
                    OutputStream out = new FileOutputStream(target);
                    try {
                        for (int n; (n = in.read(buffer)) > 0; ) {
                            out.write(buffer, 0, n);
                            if ((done += n) > total + (1 << 20)) throw new Refused("This .zip is damaged.");
                            int now = total > 0 ? (int) (done * 1000 / total) : 0;
                            if (progress != null && now != shown) progress.at(shown = now);
                        }
                    } finally {
                        out.close();
                    }
                } finally {
                    in.close();
                }
            }
            if (picture != null) {
                InputStream in = zip.getInputStream(picture);
                try {
                    OutputStream out = new FileOutputStream(new File(fresh, "mod.png"));
                    try {
                        for (int n; (n = in.read(buffer)) > 0; ) out.write(buffer, 0, n);
                    } finally {
                        out.close();
                    }
                } finally {
                    in.close();
                }
            }
            StringBuilder names = new StringBuilder();
            for (String name : mod.files) names.append(name).append('\n');
            write(new File(fresh, "files.txt"), names.toString());
            Mod old = load(mod.id);
            if (old != null) delete(old);
            File place = new File(store, mod.id);
            remove(place);
            if (!fresh.renameTo(place)) throw new IOException("cannot write " + place);
            save(mod);
            if (hasCode(mod) && units(mod) == 0) return java.util.Collections.singletonList(mod);     // l'écran demande d'abord
            set(mod, true);
            List<Mod> parts = split(mod, true);
            for (Mod part : parts) if (hasCode(part)) set(part, false);
            return parts;
        } finally {
            zip.close();
            remove(fresh);
        }
    }

    /** Vrai si ce .zip ressemble à un mod : seule la table des matières est lue. */
    static boolean isMod(File file) {
        try {
            ZipFile zip = new ZipFile(file);
            try {
                for (Enumeration<? extends ZipEntry> e = zip.entries(); e.hasMoreElements(); ) {
                    String name = e.nextElement().getName().replace('\\', '/'), before = before(name);
                    if (before != null && allowed(name.substring(before.length()))) return true;
                }
            } finally {
                zip.close();
            }
        } catch (IOException e) {
            // illisible ou pas fini de télécharger
        } catch (IllegalArgumentException e) {
            // noms illisibles
        }
        return false;
    }

    /** Les mods en .zip de ces dossiers, les plus récents d'abord. Ne descend pas trop loin, ni trop longtemps. */
    static List<File> find(List<File> roots) {
        List<File> found = new ArrayList<File>();
        Set<String> seen = new java.util.HashSet<String>();
        long end = System.currentTimeMillis() + 20000;
        for (File root : roots) find(root, 0, seen, found, end);
        final Map<File, Long> dates = new HashMap<File, Long>();
        for (File file : found) dates.put(file, file.lastModified());
        Collections.sort(found, new Comparator<File>() {
            @Override public int compare(File a, File b) { return dates.get(b).compareTo(dates.get(a)); }
        });
        return found;
    }

    private static void find(File folder, int depth, Set<String> seen, List<File> found, long end) {
        if (depth > 6 || found.size() >= 300 || System.currentTimeMillis() > end) return;
        File[] all;
        try {
            if (!seen.add(folder.getCanonicalPath())) return;       // le même stockage a souvent plusieurs noms
            all = folder.listFiles();
        } catch (IOException e) {
            return;
        }
        if (all == null) return;
        for (File one : all) {
            String name = one.getName();
            if (System.currentTimeMillis() > end) return;
            if (name.startsWith(".")) continue;
            if (one.isDirectory()) {
                if (!name.equals("Android")) find(one, depth + 1, seen, found, end);
            } else if (name.toLowerCase(Locale.ROOT).endsWith(".zip")) {
                try {
                    if (seen.add(one.getCanonicalPath()) && isMod(one)) found.add(one);
                } catch (IOException e) {
                    // au suivant
                }
            }
        }
    }

    /** Ce qui précède cards/, sounds/... dans un chemin, ou null. */
    private static String before(String name) {
        String[] part = name.split("/");
        StringBuilder start = new StringBuilder();
        for (int i = 0; i + 1 < part.length; i++) {
            for (String folder : FOLDERS) if (part[i].equals(folder)) return start.toString();
            start.append(part[i]).append('/');
        }
        return null;
    }

    static boolean allowed(String name) {
        String[] part = name.split("/", -1);
        if (part.length < 2 || part.length > 8 || name.length() > 200) return false;
        boolean known = false;
        for (String folder : FOLDERS) known |= part[0].equals(folder);
        if (!known) return false;
        for (String one : part) if (one.length() == 0 || one.startsWith(".") || one.matches(".*[\\x00-\\x1f:*?\"<>|\\\\].*")) return false;
        String last = name.substring(name.lastIndexOf('.') + 1).toLowerCase(Locale.ROOT);
        if (last.equals("dll")) return in(name.toLowerCase(Locale.ROOT), "code", ".dll");     // du code : nulle part ailleurs
        for (String type : TYPES) if (last.equals(type)) return true;
        return false;
    }

    private static String id(String name, Mod mod) {
        int kind = kind(mod);
        return (kind == 1 ? "card-" : kind == 2 ? "stage-" : "") + id(name);
    }

    private static String id(String name) {
        String id = name.toLowerCase(Locale.ROOT).replaceAll("[^a-z0-9]+", "-").replaceAll("^-|-$", "");
        if (id.length() > 60) id = id.substring(0, 60);
        return id.length() > 0 ? id : "mod-" + Integer.toHexString(name.hashCode());
    }

    // --- Fichiers -----------------------------------------------------------------------

    private static void folder(File folder) throws IOException {
        if (!folder.isDirectory() && !folder.mkdirs() && !folder.isDirectory()) throw new IOException("cannot create " + folder);
    }

    private static void move(File from, File to) throws IOException {
        folder(to.getParentFile());
        if (to.isFile() && !to.delete() || !from.renameTo(to)) throw new IOException("cannot move " + from.getName());
    }

    private static boolean same(File a, File b) throws IOException {
        if (a.length() != b.length()) return false;
        byte[] x = new byte[1 << 16], y = new byte[1 << 16];
        InputStream one = new FileInputStream(a);
        try {
            InputStream two = new FileInputStream(b);
            try {
                for (int n; (n = one.read(x)) > 0; ) {
                    for (int at = 0, m; at < n; at += m) if ((m = two.read(y, at, n - at)) <= 0) return false;
                    for (int i = 0; i < n; i++) if (x[i] != y[i]) return false;
                }
                return true;
            } finally {
                two.close();
            }
        } finally {
            one.close();
        }
    }

    private static boolean empty(File folder) {
        File[] all = folder.listFiles();
        if (all == null) return false;
        boolean clear = true;
        for (File one : all) clear &= one.isDirectory() && empty(one) && one.delete();
        return clear;
    }

    private static void remove(File file) {
        File[] all = file.listFiles();
        if (all != null) for (File one : all) remove(one);
        file.delete();
    }

    private static void write(File file, String text) throws IOException {
        folder(file.getParentFile());
        File temporary = new File(file.getPath() + ".new");
        Writer out = new OutputStreamWriter(new FileOutputStream(temporary), "UTF-8");
        try {
            out.write(text);
        } finally {
            out.close();
        }
        move(temporary, file);
    }

    private static List<String> lines(InputStream in) throws IOException {
        try {
            List<String> all = new ArrayList<String>();
            BufferedReader reader = new BufferedReader(new InputStreamReader(in, "UTF-8"));
            for (String line; (line = reader.readLine()) != null; ) if (line.trim().length() > 0) all.add(line.replace("\uFEFF", "").trim());
            return all;
        } finally {
            in.close();
        }
    }

    private static Map<String, String> info(InputStream in) throws IOException {
        Map<String, String> info = new HashMap<String, String>();
        for (String line : lines(in)) {
            int cut = line.indexOf('=');
            if (cut > 0) info.put(line.substring(0, cut).trim().toLowerCase(Locale.ROOT), line.substring(cut + 1).trim());
        }
        return info;
    }

    private static String value(Map<String, String> info, String key, String other) {
        String value = info.get(key);
        if (value == null || value.length() == 0) return other;
        return value.length() > 300 ? value.substring(0, 300) : value;
    }

    private static String join(String[] words) {
        StringBuilder text = new StringBuilder();
        for (int i = 0; i < words.length; i++) text.append(i == 0 ? "" : i == words.length - 1 ? " or " : ", ").append(words[i]);
        return text.toString();
    }
}
