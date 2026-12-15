// Live AI DJ quality test: does "Ask the DJ" stay in the crowd's musical world? Builds rooms whose guests requested
// songs from one scene (Russian rap/pop, Ukrainian pop, K-pop, reggaeton), asks the DJ with each quick-chip intent,
// and scores how many suggestions belong to that scene. Also checks that a free-text request can leave the scene.
// Uses ~10 LLM calls. Usage: node dj-crowd-test.mjs [scene…]   (QUEFY_API, default http://localhost:5080)
const BASE = process.env.QUEFY_API ?? "http://localhost:5080";
const API = `${BASE}/api/v1`;
const log = (...a) => console.log(...a);
let failures = 0;
const check = (ok, msg) => { log(ok ? "  PASS" : "  FAIL", msg); if (!ok) failures++; };

async function call(method, path, token, body, headers = {}) {
  const started = Date.now();
  const res = await fetch(API + path, {
    method,
    headers: { "Content-Type": "application/json", ...(token ? { Authorization: `Bearer ${token}` } : {}), ...headers },
    body: body ? JSON.stringify(body) : undefined,
  });
  const text = await res.text();
  return { status: res.status, body: text ? JSON.parse(text) : null, ms: Date.now() - started };
}

const cyrillic = (s) => /[Ѐ-ӿ]/.test(s);
const hangul = (s) => /[가-힯]/.test(s);

// Each scene: what the guests request, and how to tell a suggestion belongs to it (script or a known-artist list).
const SCENES = {
  russian: {
    songs: ["Макс Корж Мотылёк", "MiyaGi Эндшпиль I Got Love", "Oxxxymiron Город под подошвой", "ComedoZ Ямайка", "Artik Asti Грустный дэнс", "Скриптонит Положение"],
    artists: ["miyagi", "andy panda", "скриптонит", "oxxxymiron", "макс корж", "artik", "jony", "hammali", "navai", "элджей", "feduk", "morgenshtern", "big baby tape", "kizaru", "macan", "баста", "noize mc", "zivert", "мот", "тимати", "егор крид", "anna asti", "ханна", "время и стекло", "zoloto", "мияги", "эндшпиль", "thrill pill", "obladaet", "платина", "pharaoh", "boulevard depo", "face", "lsp", "ic3peak", "хаски", "monetochka", "монеточка", "звери", "сплин", "ленинград", "jah khalib", "rauf", "faik", "markul", "tanir", "tyomcha", "gayazov", "dabro", "instasamka", "slava marlow", "шайни", "мс", "кино", "ramil", "the limba", "xcho", "elman", "mona", "bahh tee", "eldzhey", "loqiemean", "пика", "каста", "грот", "ATL", "smoky mo"],
    belongs: (t) => cyrillic(`${t.title} ${t.artist}`),
  },
  ukrainian: {
    songs: ["KALUSH Стефанія", "Jerry Heil Ой, на горі", "Go_A Шум", "Артем Пивоваров Батьківщина", "Христина Соловій Тримай", "Tina Karol Скандал"],
    artists: ["kalush", "jerry heil", "go_a", "go a", "пивоваров", "pivovarov", "соловій", "tina karol", "тіна кароль", "okean elzy", "океан ельзи", "dakhabrakha", "onuka", "max barskih", "макс барських", "alyona alyona", "alyosha", "jamala", "джамала", "monatik", "монатік", "the hardkiss", "klavdia petrivna", "wellboy", "kola", "тоня матвієнко", "skofka", "probass", "hardi", "latexfauna", "kazka", "меловін", "melovin", "мюслі uа", "boombox", "бумбокс", "антитіла", "antytila", "kozak system", "один в каное", "mamarika", "zlata ognevich", "ivan navi", "іван наві", "dorofeeva", "дорофєєва", "positiff", "nikita kiselev", "tvorchi", "kalush orchestra", "khrystyna soloviy", "artem pivovarov", "mélovin", "christina soloviy", "nk", "nastya kamenskih", "potap", "потап", "время и стекло", "yaktak", "якtak", "michelle andrade", "мішель андраде", "laud", "the unsleeping", "alina pash", "аліна паш", "мавка", "sadsvit", "крихітка", "kryhitka", "kurgan & agregat", "курган", "jerry", "ptashka", "teslenko", "тесленко", "фіолет", "fiolet"],
    belongs: (t) => cyrillic(`${t.title} ${t.artist}`),
  },
  kpop: {
    songs: ["BTS Dynamite", "BLACKPINK How You Like That", "NewJeans Super Shy", "Stray Kids S-Class", "TWICE Fancy", "aespa Supernova"],
    artists: ["bts", "blackpink", "newjeans", "stray kids", "twice", "aespa", "itzy", "ive", "le sserafim", "seventeen", "exo", "red velvet", "nct", "txt", "tomorrow x together", "enhypen", "(g)i-dle", "gi-dle", "jennie", "lisa", "rosé", "rose", "jisoo", "jungkook", "jimin", "v", "j-hope", "suga", "agust d", "bigbang", "psy", "iu", "mamamoo", "ateez", "babymonster", "illit", "kiss of life", "zerobaseone", "riize", "nmixx", "kep1er", "fifty fifty", "stayc", "everglow", "monsta x", "got7", "shinee", "taeyang", "g-dragon", "chungha", "sunmi", "hwasa", "zico", "day6", "treasure", "boynextdoor", "xg", "katseye", "girls' generation", "2ne1", "apink", "oh my girl", "wonder girls", "super junior", "taemin", "baekhyun", "kai", "ten", "winter", "karina", "le sserafim", "tws", "plave", "qwer", "meovv", "aespa", "izna"],
    belongs: (t) => hangul(`${t.title} ${t.artist}`),
  },
  latin: {
    songs: ["Bad Bunny Tití Me Preguntó", "Karol G Provenza", "Daddy Yankee Gasolina", "J Balvin Mi Gente", "Rosalía Despechá", "Peso Pluma Ella Baila Sola"],
    artists: ["bad bunny", "karol g", "daddy yankee", "j balvin", "rosalía", "rosalia", "peso pluma", "ozuna", "anuel aa", "maluma", "nicky jam", "feid", "rauw alejandro", "myke towers", "sech", "farruko", "don omar", "wisin", "yandel", "becky g", "natti natasha", "shakira", "luis fonsi", "camilo", "sebastián yatra", "sebastian yatra", "manuel turizo", "young miko", "quevedo", "bizarrap", "tini", "maria becerra", "emilia", "nathy peluso", "grupo frontera", "fuerza regida", "junior h", "natanael cano", "eslabon armado", "jhayco", "jhay cortez", "arcángel", "arcangel", "de la ghetto", "lunay", "c. tangana", "c tangana", "j. balvin", "ñengo flow", "tainy", "mora", "eladio carrión", "eladio carrion", "blessd", "ryan castro", "kali uchis", "marc anthony", "romeo santos", "prince royce", "enrique iglesias", "pitbull", "ricky martin", "chencho corleone", "residente", "calle 13", "tego calderón", "ivy queen", "zion & lennox", "plan b", "cnco", "paulo londra", "duki", "trueno", "lali", "bad gyal", "aitana", "omar courtz", "dei v", "danny ocean", "gente de zona", "jowell & randy", "kevin roldan", "lenny tavárez", "piso 21", "reik", "ptazeta", "belén aguilera", "belen aguilera", "ca7riel", "paco amoroso", "chanel", "eslabon armado", "bomba estéreo", "los ángeles azules", "carin leon", "xavi", "yng lvcas", "el alfa", "tokischa", "la factoría", "álvaro díaz", "sofía reyes", "nicki nicole", "lola índigo", "mau y ricky", "morat", "dellafuente", "rels b"],
    belongs: () => false,
  },
};

const known = (scene, t) => {
  const a = t.artist.toLowerCase();
  return scene.belongs(t) || scene.artists.some((k) => a.includes(k.toLowerCase()));
};

const host = (await call("POST", "/auth/device", null, { displayName: "DJ Test Host", locale: "uk" })).body;
const guest = (await call("POST", "/auth/device", null, { displayName: "DJ Test Guest", locale: "en" })).body;
const settings = { maxPendingPerGuest: 20, addCooldownSeconds: 0, skipRatio: 0.5, allowExplicit: true, maxTrackMinutes: 10, recentRepeatMinutes: 60, vibePolicy: "off", autoFill: false, guestsCanAdd: true, maxMembers: 150, aiBudget: 400 };

async function crowdRoom(name, songs) {
  const room = (await call("POST", "/rooms", host.accessToken, { name, settings })).body;
  await call("POST", `/rooms/by-code/${room.code}/join`, guest.accessToken);
  const added = [];
  for (const q of songs) {
    const r = await call("GET", `/catalog/search?q=${encodeURIComponent(q)}&limit=3`, guest.accessToken);
    const track = r.body?.items?.[0];
    if (!track) { log("  (no catalog hit for", q, ")"); continue; }
    const a = await call("POST", `/rooms/${room.id}/queue`, guest.accessToken, { trackRef: track.ref }, { "Idempotency-Key": crypto.randomUUID() });
    if (a.status === 201) added.push(`${track.artist} – ${track.title}`);
    else log("  add failed", a.status, a.body?.code, q);
  }
  log(`  crowd requested: ${added.join(" | ")}`);
  return room;
}

async function ask(room, body, label) {
  const dj = await call("POST", `/rooms/${room.id}/dj/suggest`, guest.accessToken, body);
  log(`  ${label}: ${dj.status} ${dj.ms} ms, source ${dj.body?.source}`);
  for (const s of dj.body?.items ?? []) log(`    ${s.track.explicit ? "🅴 " : ""}${s.track.artist} – ${s.track.title}  · ${s.reason ?? ""}`);
  return dj.body?.items?.map((s) => s.track) ?? [];
}

const only = process.argv.slice(2);
for (const [key, scene] of Object.entries(SCENES)) {
  if (only.length && !only.includes(key)) continue;
  log(`\n▶ ${key}`);
  const room = await crowdRoom(`DJ ${key}`, scene.songs);
  for (const intent of ["similar", "surprise"]) {
    const tracks = await ask(room, { prompt: null, intent }, intent);
    const inScene = tracks.filter((t) => known(scene, t)).length;
    check(tracks.length >= 3, `${intent}: ${tracks.length} suggestions`);
    check(tracks.length > 0 && inScene / tracks.length >= 0.6, `${intent}: ${inScene}/${tracks.length} in the ${key} scene`);
  }
  if (key === "russian") {
    const tracks = await ask(room, { prompt: "some classic 80s English rock please", intent: null }, "free text: 80s English rock");
    const latin = tracks.filter((t) => !cyrillic(`${t.title} ${t.artist}`)).length;
    check(tracks.length > 0 && latin / tracks.length >= 0.6, `free text leaves the scene: ${latin}/${tracks.length} Latin-script`);
  }
  await call("POST", `/rooms/${room.id}/end`, host.accessToken);
}

log(failures ? `\n${failures} check(s) failed` : "\nall checks passed");
process.exit(failures ? 1 : 0);
