using System.Text.Json.Nodes;
using FusionRpg.Core.Content;
using Xunit;

namespace FusionRpg.Core.Tests.Content;

public class SceneLedgerReceiptsHelpersTests
{
    static readonly string FixtureJson = "{\"outputs\":{\"contexts\":[{\"messageId\":\"m1\",\"swipeIndex\":0,\"revision\":4,\"contentHash\":\"A\",\"turn\":2},{\"messageId\":\"m2\",\"swipeIndex\":1,\"revision\":5,\"contentHash\":\"B\",\"turn\":2},{\"messageId\":\"m2\",\"swipeIndex\":1,\"revision\":5,\"contentHash\":\"B\",\"turn\":2},{\"messageId\":\"m1\",\"swipeIndex\":0,\"revision\":4,\"contentHash\":\"A\",\"turn\":2},{\"messageId\":\"m1\",\"swipeIndex\":0,\"revision\":4,\"contentHash\":\"A\",\"turn\":2},{\"messageId\":\"m3\",\"swipeIndex\":0,\"revision\":6,\"contentHash\":\"C\",\"turn\":3},{\"messageId\":\"m4\",\"swipeIndex\":0,\"revision\":7,\"contentHash\":\"D\",\"turn\":4},{\"messageId\":\"m1\",\"swipeIndex\":0,\"revision\":4,\"contentHash\":\"A\",\"turn\":2},null,null,{\"messageId\":\"m3\",\"swipeIndex\":0,\"revision\":6,\"contentHash\":\"C\",\"turn\":3},null,{\"messageId\":\"m2\",\"swipeIndex\":1,\"revision\":5,\"contentHash\":\"B\",\"turn\":2},null],\"looks\":[true,true,true,true,false,true,false,false,false],\"flat\":[[],[{\"receipt\":{\"receiptId\":\"r1\"}},{\"receipt\":{\"receiptId\":\"r2\"}}],[{\"receipt\":{\"receiptId\":\"single\"}}],[{\"receipt\":{\"receiptId\":\"x\"},\"keyHint\":\"a\"},{\"receipt\":{\"receiptId\":\"y\"},\"keyHint\":\"b\"}],[{\"receipt\":{\"receiptId\":\"k1\"},\"keyHint\":\"notReceipt\"}],[{\"receipt\":{\"events\":[],\"extra\":[{\"receiptId\":\"nested\"}]}}]],\"kinds\":[\"time\",\"time\",\"econ\",null,\"action\",\"check\",\"inventory\",\"story\",\"story\",null,\"action\",\"story\",null,\"ruleset\",null,\"check\",\"inventory\",\"move\"],\"secrets\":[\"a\",\"b\",\"c\",\"d\"],\"receiptEvents\":[[{\"id\":\"ev:m1:0:inventory:e1\",\"kind\":\"inventory\",\"sourceRef\":{\"chatId\":\"chat1\",\"messageId\":\"m1\",\"swipeIndex\":0,\"owner\":\"ruleset\",\"eventId\":\"ev:m1:0:inventory:e1\",\"revision\":10,\"contentHash\":\"R\"},\"actorId\":\"a1\",\"targetIds\":[\"t1\"],\"cost\":{\"minutes\":3},\"outcome\":\"added\",\"visibility\":\"public\"},{\"id\":\"ev:m1:0:action:e2\",\"kind\":\"check\",\"sourceRef\":{\"chatId\":\"chat1\",\"messageId\":\"m1\",\"swipeIndex\":0,\"owner\":\"story\",\"eventId\":\"ev:m1:0:action:e2\",\"revision\":10,\"contentHash\":\"R\"},\"after\":{\"dc\":10,\"outcome\":\"ok?\",\"result\":true,\"rolls\":[5,6],\"skill\":\"S\",\"total\":12,\"who\":\"An\"},\"outcome\":\"ok?\",\"visibility\":\"excluded\"},{\"id\":\"ev:m1:0:story:order-1-4\",\"kind\":\"story\",\"sourceRef\":{\"chatId\":\"chat1\",\"messageId\":\"m1\",\"swipeIndex\":0,\"owner\":\"ruleset\",\"eventId\":\"ev:m1:0:story:order-1-4\",\"revision\":10,\"contentHash\":\"R\"},\"before\":[\"old\"],\"after\":null,\"cost\":{\"minutes\":2,\"currency\":[{\"unit\":\"coin\",\"amount\":4}]},\"outcome\":\"success\",\"visibility\":\"excluded\"},{\"id\":\"ev:m1:0:action:order-1-6\",\"kind\":\"action\",\"sourceRef\":{\"chatId\":\"chat1\",\"messageId\":\"m1\",\"swipeIndex\":0,\"owner\":\"ruleset\",\"eventId\":\"ev:m1:0:action:order-1-6\",\"revision\":10,\"contentHash\":\"R\"},\"actorId\":\"a2\",\"before\":\"x\",\"after\":{\"y\":2},\"cost\":{\"minutes\":5},\"outcome\":\"failure\",\"visibility\":\"pov\"}],[{\"id\":\"ev:m1:0:move:rcpt2\",\"kind\":\"move\",\"sourceRef\":{\"chatId\":\"chat1\",\"messageId\":\"m1\",\"swipeIndex\":0,\"owner\":\"engine\",\"eventId\":\"ev:m1:0:move:rcpt2\",\"revision\":4,\"contentHash\":\"R2\"},\"after\":{\"location\":\"B\"},\"outcome\":\"moved\",\"visibility\":\"public\"}],[{\"id\":\"ev:m1:0:action:rcpt3\",\"kind\":\"action\",\"sourceRef\":{\"chatId\":\"chat1\",\"messageId\":\"m1\",\"swipeIndex\":0,\"owner\":\"studio\",\"eventId\":\"ev:m1:0:action:rcpt3\",\"revision\":4,\"contentHash\":\"R3\"},\"actorId\":\"a3\",\"targetIds\":[\"t1\",\"t2\"],\"before\":{\"gold\":20},\"after\":{\"action\":\"buy\",\"outcome\":true,\"paid\":{\"currency\":[{\"amount\":10,\"unit\":\"gold\"}]},\"price\":\"10 gold\"},\"cost\":{\"currency\":[{\"unit\":\"gold\",\"amount\":10}]},\"outcome\":\"success\",\"visibility\":\"excluded\"}],[{\"id\":\"ev:m1:0:action:order-4\",\"kind\":\"action\",\"sourceRef\":{\"chatId\":\"chat1\",\"messageId\":\"m1\",\"swipeIndex\":0,\"owner\":\"engine\",\"eventId\":\"ev:m1:0:action:order-4\",\"revision\":4,\"contentHash\":\"R4\"},\"after\":{\"action\":\"sell\",\"count\":1,\"dc\":10,\"item\":\"Sword\",\"outcome\":\"sold\",\"skill\":\"x\",\"target\":\"t\",\"total\":11},\"outcome\":\"sold\",\"visibility\":\"public\"}],[{\"id\":\"ev:m1:0:action:req5\",\"kind\":\"action\",\"sourceRef\":{\"chatId\":\"chat1\",\"messageId\":\"m1\",\"swipeIndex\":0,\"owner\":\"engine\",\"eventId\":\"ev:m1:0:action:req5\",\"revision\":4,\"contentHash\":\"R5\"},\"after\":{\"action\":\"wait\",\"paid\":[{\"amount\":2,\"unit\":\"coin\"}]},\"outcome\":\"wait\",\"visibility\":\"pov\"}],[{\"id\":\"ev:m1:0:action:order-6\",\"kind\":\"action\",\"sourceRef\":{\"chatId\":\"chat1\",\"messageId\":\"m1\",\"swipeIndex\":0,\"owner\":\"engine\",\"eventId\":\"ev:m1:0:action:order-6\",\"revision\":4,\"contentHash\":\"R6\"},\"after\":{\"received\":5},\"outcome\":\"ok\",\"visibility\":\"public\"}],[]],\"receiptExcluded\":[\"S\",\"ok?\",\"An\",\"ok?\",\"old\",\"success\"],\"knowledge\":{\"strings\":[[\"f1\",\"i1\",\"s\",\"t\",\"c\",\"l\",\"n\",\"su\",\"e1\",\"e2\"],[]],\"classify\":[{\"accessible\":true,\"secret\":false},{\"accessible\":false,\"secret\":true},{\"accessible\":false,\"secret\":true},{\"accessible\":false,\"secret\":true},{\"accessible\":false,\"secret\":false},{\"accessible\":false,\"secret\":false},{\"accessible\":true,\"secret\":false},{\"accessible\":true,\"secret\":false},{\"accessible\":false,\"secret\":false},{\"accessible\":true,\"secret\":false},{\"accessible\":true,\"secret\":false},{\"accessible\":true,\"secret\":false},{\"accessible\":true,\"secret\":false},{\"accessible\":true,\"secret\":false},{\"accessible\":false,\"secret\":false},{\"accessible\":false,\"secret\":true},null],\"holderAllowed\":[true,true,true,true,true,false,false,true,true],\"changeFrom\":[{\"factId\":\"f1\",\"holderId\":\"pc\",\"via\":\"view\"},{\"factId\":\"id1\",\"holderId\":\"npc\",\"via\":\"scroll\"},{\"factId\":\"i\",\"holderId\":\"h\",\"via\":\"s\"},null]},\"processKnowledge\":[[{\"factId\":\"f1\",\"holderId\":\"pc\",\"via\":\"view\"},{\"factId\":\"f2\",\"holderId\":\"public\",\"via\":\"view\"},{\"factId\":\"f3\",\"holderId\":\"pc\",\"via\":\"read\"}],[{\"factId\":\"bf1\",\"holderId\":\"public\",\"via\":\"view\"},{\"factId\":\"bf2\",\"holderId\":\"pc\",\"via\":\"view\"},{\"factId\":\"c2\",\"holderId\":\"party\",\"via\":\"view\"},{\"factId\":\"e1\",\"holderId\":\"public\",\"via\":\"view\"},{\"factId\":\"f1\",\"holderId\":\"pc\",\"via\":\"view\"}],[],[]],\"knowledgeExcluded\":[\"f4\",\"hidden by holder\",\"sum4\",\"f5\",\"id5\",\"secret text 5\",\"f6\",\"ex6\",\"ex0\",\"f2\",\"bad holder\",\"c1\"],\"threads\":[[\"t11\",\"t2\"],[],[],[],[],[],[]],\"threadExcluded\":[\"t5\",\"Secret Title\",\"Sum5\",\"id6\",\"t6\",\"Name6\",\"t7\",\"tid7\",\"obj2\",\"ObjName\"],\"resolver\":{\"one\":[\"c-an\",\"c-an\",null,null,\"b1\",\"t1\",null,\"p1\",\"o1\",\"n1\",\"n2\",\"old\",null,null,null,null,null],\"two\":[\"c-an\",\"c-an\",null,null,\"b1\",\"t1\",null,null,null,null,null,\"old2\",null,null,null,null,null],\"three\":[null,null,null,null,null,null,null,null,null,null,null,null,\"m1\",null,null,null,null]},\"required\":[[{\"eventId\":\"\",\"text\":\"a\"},{\"eventId\":\"\",\"text\":\"b\"}],[{\"eventId\":\"\",\"text\":\"s1\"},{\"eventId\":\"1\",\"text\":\"t3\"},{\"eventId\":\"3\",\"text\":\"f1\"},{\"eventId\":\"e1\",\"text\":\"t1\"},{\"eventId\":\"e1\",\"text\":\"t4\"},{\"eventId\":\"e1\",\"text\":\"v1\"},{\"eventId\":\"e2\",\"text\":\"t2\"}],[],[]],\"snapshots\":[{\"k\":null,\"v\":null},{\"k\":1,\"v\":{\"time\":\"08:00\",\"location\":\"X\"}},{\"k\":2,\"v\":{\"date\":\"1\",\"time\":\"08:00\",\"location\":\"Chợ\",\"weather\":\"sun\",\"temperature\":20,\"presentCharacters\":[{\"characterId\":\"a\",\"name\":\"An\",\"stats\":{\"a\":{\"c\":3,\"d\":2},\"z\":1}},{\"characterId\":\"5\"},{\"name\":\"OnlyName\"}],\"playerStats\":{\"hp\":3},\"personaStats\":{\"mp\":2},\"rulesetLive\":{\"pc\":{\"pools\":{\"hp\":3},\"tracks\":{\"t\":1},\"wounds\":{\"a\":1},\"conditions\":null},\"z\":{\"abilities\":{\"s\":2}}},\"rulesetClocks\":[{\"name\":\"C1\",\"size\":4,\"filled\":2}],\"placeId\":\"p1\",\"stateRevision\":3,\"clockMinutes\":12}},{\"k\":3,\"v\":{\"location\":\" Bến \",\"rulesetLive\":{},\"rulesetClocks\":[]}},{\"k\":4,\"v\":{\"location\":\"Village\",\"presentCharacters\":[],\"placeId\":\"v1\"}},{\"k\":5,\"v\":{\"location\":\"NoMap\"}}],\"f2\":{\"placeIds\":{\"Bến\":\"p1\",\"Bến Cũ\":\"p2\",\"Chợ\":\"p3\",\"Đồi\":\"p4\",\"Special\":\"sp1\",\"Biển\":\"p5\"},\"lookups\":[\"p1\",\"p1\",\"p2\",\"p3\",null,\"p4\",null,\"p5\",\"sp1\",null,null,null,null],\"journal\":{\"where\":[\"Bến\",\"Chợ\"],\"story\":[{\"flag\":\"q1\",\"title\":\"Title1\",\"text\":\"Text1\",\"done\":true,\"progress\":{\"at\":2,\"goal\":5}},{\"flag\":\"q2\",\"title\":\"Name2\",\"text\":\"Desc2\",\"done\":false},{\"flag\":\"q3\",\"title\":\"q3\",\"done\":false}],\"clocks\":[{\"flag\":\"c1\",\"title\":\"Clock1\",\"segments\":4,\"filled\":2,\"full\":true,\"text\":\"t1\"},{\"flag\":\"c2\",\"title\":\"Name2\",\"segments\":3,\"filled\":3,\"full\":true},{\"flag\":\"c4\",\"title\":\"c4\",\"segments\":4,\"filled\":1,\"full\":true}],\"ending\":{\"id\":\"end1\",\"title\":\"End Title\",\"epilogue\":\"Epilogue\"}}},\"f2Empty\":[{},null,null,{\"where\":[\"Y\"],\"story\":[],\"clocks\":[],\"ending\":null},{\"where\":[\"Z\"],\"story\":[],\"clocks\":[],\"ending\":null}],\"map\":[{\"keys\":[],\"values\":[]},{\"keys\":[\"m1:0\",\"m2:1\",\"m3:2\",\"m4:0\"],\"values\":[{\"messageId\":\"m1\",\"swipeIndex\":0,\"data\":4},{\"message\":\"m2\",\"swipe\":\"1\",\"data\":2},{\"source\":{\"message\":\"m3\",\"swipe\":2},\"data\":3},{\"message\":\"m4\",\"swipe\":\"bad\",\"data\":5}]},{\"keys\":[\"a\",\"b\",\"c\"],\"values\":[{\"x\":1},null,5]}],\"findSnap\":[{\"snapshot\":{\"time\":\"08:00\",\"location\":\"A\",\"placeId\":\"pa\",\"stateRevision\":2},\"source\":{\"message\":\"m1\",\"swipe\":0}},{\"snapshot\":{\"time\":\"08:00\",\"location\":\"A\",\"stateRevision\":2},\"source\":{\"message\":\"m1\",\"swipe\":0}},{\"snapshot\":{\"time\":\"10:00\",\"location\":\"C\",\"presentCharacters\":[{\"characterId\":\"x\",\"name\":\"X\"}]},\"source\":{\"message\":\"m3\",\"swipe\":0}},{\"snapshot\":{\"time\":\"08:00\",\"location\":\"A\",\"stateRevision\":2},\"source\":{\"message\":\"m1\",\"swipe\":0}},null],\"plain\":[{\"a\":[1,{\"c\":3,\"d\":2},null],\"b\":null,\"z\":1},[1,[2,[3,[4,[5,[6,[7]]]]]]],\"x\",null]},\"ctx_cases\":[{\"receipt\":{\"sourceRef\":{\"messageId\":\"m1\",\"swipeIndex\":0}},\"keyHint\":null,\"nullReceipt\":false},{\"receipt\":{\"messageId\":\"m2\",\"swipeIndex\":1},\"keyHint\":null,\"nullReceipt\":false},{\"receipt\":{},\"keyHint\":\"m2:1\",\"nullReceipt\":false},{\"receipt\":{},\"keyHint\":\"m1:0\",\"nullReceipt\":false},{\"receipt\":{\"source\":{\"message\":\"m1\"},\"swipe\":0},\"keyHint\":null,\"nullReceipt\":false},{\"receipt\":{\"turn\":3},\"keyHint\":null,\"nullReceipt\":false},{\"receipt\":{\"turnNumber\":4},\"keyHint\":null,\"nullReceipt\":false},{\"receipt\":{\"messageId\":\"m1\"},\"keyHint\":null,\"nullReceipt\":false},{\"receipt\":{\"messageId\":\"no\"},\"keyHint\":\"m2:1\",\"nullReceipt\":false},{\"receipt\":{},\"keyHint\":\"m2\",\"nullReceipt\":false},{\"receipt\":{\"messageId\":\"\",\"turn\":3},\"keyHint\":null,\"nullReceipt\":false},{\"receipt\":{\"messageId\":\"\",\"turn\":9},\"keyHint\":null,\"nullReceipt\":false},{\"receipt\":{\"message_id\":\"m2\",\"swipeIndex\":\"1\"},\"keyHint\":null,\"nullReceipt\":false},{\"receipt\":null,\"keyHint\":null,\"nullReceipt\":true}],\"looks_inputs\":[{\"events\":[]},{\"receiptId\":\"r\"},{\"sourceRef\":{}},{\"action\":\"a\",\"outcome\":\"o\"},{\"action\":\"a\"},{\"messageId\":\"m\",\"kind\":\"k\"},{\"messageId\":\"m\"},null,[]],\"flat_inputs\":[null,[{\"receiptId\":\"r1\"},[{\"receiptId\":\"r2\"},5,null],3],{\"receiptId\":\"single\"},{\"a\":[{\"receiptId\":\"x\"},null],\"b\":{\"receiptId\":\"y\"},\"c\":5,\"d\":[],\"e\":\"str\"},{\"notReceipt\":[{\"receiptId\":\"k1\"}],\"action\":\"x\"},{\"events\":[],\"extra\":[{\"receiptId\":\"nested\"}]}],\"kind_inputs\":[[\"time\",null],[\"Sim.Weather\",{\"action\":\"x\"}],[\"market.sell\",{}],[\"unknown\",null],[\"\",{\"action\":\"a\"}],[\"\",{\"skill\":\"s\"}],[\"\",{\"item\":\"i\"}],[\"\",{\"set\":1}],[\"\",{\"show\":1}],[\"\",{}],[null,{\"action\":\"a\"}],[\"story.event\",{}],[\"time.foo\",{}],[\"progress.x\",{}],[\"battle.combat\",{}],[\"CHECK\",{}],[\"loot\",{}],[\"move.here\",{}]],\"secrets_input\":[\" a \",[\" b \",null,5],{\"x\":\" c \",\"y\":[\"\",\"  \"],\"z\":{\"q\":\"d\"}},true],\"receipt_inputs\":[{\"receiptId\":\"rcpt1\",\"owner\":\"ruleset\",\"stateRevision\":10,\"events\":[{\"eventId\":\"e1\",\"kind\":\"inventory\",\"data\":{\"action\":\"add\",\"item\":\"A\",\"count\":2,\"minutes\":3},\"outcome\":\"added\",\"actorId\":\"a1\",\"targetIds\":[\"t1\"],\"visibility\":\"public\"},{\"id\":\"e2\",\"type\":\"check\",\"ok\":true,\"data\":{\"skill\":\"S\",\"dc\":10,\"total\":12,\"result\":true,\"rolls\":[5,6],\"who\":\"An\",\"outcome\":\"ok?\"},\"sourceRef\":{\"owner\":\"story\"},\"visibility\":\"gm\"},{\"kind\":\"sim.weather\",\"ok\":false,\"data\":{\"outcome\":\"bad\"}},{\"kind\":\"market\",\"accepted\":false,\"outcome\":\"no\"},{\"kind\":\"story\",\"after\":null,\"data\":{\"now\":{\"x\":1,\"a\":2},\"outcome\":true,\"cost\":{\"minutes\":2,\"currency\":[{\"unit\":\"coin\",\"amount\":4}]}},\"before\":[\"old\"],\"visibility\":\"excluded\"},null,{\"kind\":\"action\",\"before\":\"x\",\"after\":{\"y\":2},\"outcome\":false,\"data\":{\"minutes\":\"5\",\"actorId\":\"a2\",\"visibility\":\"pov\"}}]},{\"receiptId\":\"rcpt2\",\"event\":{\"kind\":\"move\",\"after\":{\"location\":\"B\"},\"outcome\":\"moved\"}},{\"action\":\"buy\",\"receiptId\":\"rcpt3\",\"price\":\"10 gold\",\"outcome\":true,\"actorId\":\"a3\",\"targetIds\":[\"t2\",\"t1\"],\"visibility\":\"secret\",\"before\":{\"gold\":20},\"paid\":{\"currency\":[{\"unit\":\"gold\",\"amount\":10}]},\"owner\":\"studio\"},{\"action\":\"sell\",\"outcome\":\"sold\",\"item\":\"Sword\",\"count\":1,\"skill\":\"x\",\"dc\":10,\"total\":11,\"target\":\"t\"},{\"action\":\"wait\",\"paid\":[{\"unit\":\"coin\",\"amount\":2}],\"visibility\":\"pov\",\"requestId\":\"req5\"},{\"received\":5},{\"events\":[]}],\"k_strings\":[{\"factId\":\" f1 \",\"id\":\"i1\",\"secret\":\"s\",\"text\":\" t \",\"value\":5,\"content\":\" c \",\"label\":\" l \",\"name\":\" n \",\"summary\":\" su \",\"excluded\":[\"e1\",\"\",\" e2 \"]},null],\"k_classify_cases\":[[{\"visibility\":\"public\"},false,\"pc\"],[{\"visibility\":\"secret\"},false,\"pc\"],[{\"secret\":true},false,\"pc\"],[{\"visibility\":\"gm\"},false,\"pc\"],[{\"visibility\":\"pov\"},false,\"pc\"],[{\"visibility\":\"pov\"},false,\"npc\"],[{\"visibility\":\"pc\"},false,\"pc\"],[{\"visibility\":\"player\"},false,\"pc\"],[{\"holderId\":\"npc\"},false,\"pc\"],[{\"holderId\":\"pc\"},false,\"pc\"],[{\"holders\":[\"party\"]},false,\"pc\"],[{\"holders\":[\"public\"]},false,\"npc\"],[{\"holders\":[\"*\"]},false,\"npc\"],[{},true,\"pc\"],[{},false,\"pc\"],[{\"visibility\":\"GM-ONLY\"},false,\"pc\"],[null,false,\"pc\"]],\"k_allowed\":[[\"\",\"pc\"],[\"pc\",\"pc\"],[\"party\",\"pc\"],[\"public\",\"pc\"],[\"*\",\"pc\"],[\"npc\",\"pc\"],[\"pc\",\"npc\"],[\"npc\",\"npc\"],[\" party \",\"pc\"]],\"k_changes\":[{\"factId\":\"f1\"},{\"id\":\" id1 \",\"holderId\":\" npc \",\"via\":\" scroll \"},{\"id\":\"i\",\"holder\":\"h\",\"source\":\"s\"},{}],\"k_proc_cases\":[[[{\"id\":\"f1\",\"text\":\"secret one\",\"value\":\"v1\"},{\"id\":\"f2\",\"visibility\":\"public\",\"holderId\":\"public\"},{\"id\":\"f3\",\"via\":\"read\",\"text\":\"t3\"},{\"factId\":\"f4\",\"holderId\":\"npc\",\"text\":\"hidden by holder\",\"summary\":\"sum4\"},{\"factId\":\"f5\",\"secret\":true,\"id\":\"id5\",\"text\":\"secret text 5\"},{\"id\":\"f6\",\"visibility\":\"gm\",\"excluded\":[\"ex6\"]}],\"pc\"],[{\"excluded\":[\"ex0\",\"\"],\"entries\":[{\"id\":\"e1\",\"visibility\":\"public\"}],\"facts\":[{\"id\":\"f1\",\"holder\":\"pc\",\"via\":\"view\"},{\"id\":\"f2\",\"holder\":\"npc\",\"text\":\"bad holder\"}],\"changes\":[{\"id\":\"c1\",\"force\":false},{\"id\":\"c2\",\"visibility\":\"pc\",\"holder\":\"party\"}],\"view\":[{\"id\":\"v1\",\"visibility\":\"pov\"},{\"id\":\"v2\",\"secret\":true,\"name\":\"vn2\"}],\"byFact\":{\"a\":{\"factId\":\"bf1\",\"holder\":\"public\"},\"b\":{\"id\":\"bf2\"}}},\"pc\"],[\"bad\",\"pc\"],[{\"view\":[{\"id\":\"npcview\",\"visibility\":\"pov\"}]},\"npc\"]],\"thread_inputs\":[[{\"id\":\" t2 \",\"visibility\":\"revealed\"},{\"id\":\"t1\",\"open\":true},{\"id\":\"t3\",\"visibility\":\"revealed\",\"status\":\"closed\"},{\"id\":\"t4\",\"visibility\":\"revealed\",\"open\":false},{\"id\":\"t5\",\"visibility\":\"gm\",\"title\":\"Secret Title\",\"summary\":\"Sum5\"},{\"threadId\":\"t6\",\"visibility\":\"secret\",\"name\":\"Name6\",\"id\":\"id6\"},{\"id\":\"t7\",\"hidden\":true,\"threadId\":\"tid7\"},{\"threadId\":\"t8\",\"thread\":{\"id\":\"tid8\",\"visibility\":\"revealed\",\"status\":\"done\"}},{\"id\":\"t9\",\"status\":\"Archived\"},{\"id\":\"t10\",\"visibility\":\"REVEALED\",\"state\":\"failed\"},{\"id\":\"t11\",\"visibility\":\"revealed\",\"state\":\"open\",\"open\":\"false\"}],{\"threads\":[{\"id\":\"obj1\"},{\"threadId\":\"obj2\",\"visibility\":\"gm\",\"name\":\"ObjName\"}]},{\"entries\":[{\"id\":\"ent1\"}]},{\"items\":[{\"id\":\"item1\"}]},{\"id\":\"single\"},[],null],\"resolver\":{\"snapshots\":[{\"presentCharacters\":[{\"name\":\"An\",\"characterId\":\"c-an\"},{\"name\":\"Dup\",\"characterId\":\"d1\"},{\"name\":\"Both\",\"characterId\":\"b1\"},{\"name\":\"NoId\"}]},{\"presentCharacters\":[{\"name\":\"An\",\"characterId\":\"c-an\"},{\"name\":\"Dup\",\"characterId\":\"d2\"},{\"name\":\"Both\",\"id\":\"b2\"},{\"name\":\"Trim\",\"characterId\":\" t1 \"},{\"name\":\"Empty\",\"characterId\":\"\"},5]}],\"people1\":{\"people\":[{\"name\":\"Bình\",\"id\":\"p1\"},{\"name\":\"Obj\",\"characterId\":\"o1\"},{\"name\":\"Npc\",\"npcId\":\"n1\"},{\"name\":\"Nested\",\"character\":{\"id\":\"n2\"}},{\"name\":\"Old\",\"id\":\"old\"}]},\"people2\":[{\"name\":\"Old\",\"id\":\"old2\"}],\"people3\":{\"x\":{\"name\":\"MapObj\",\"id\":\"m1\"}},\"names\":[\"An\",\" an \",\"Dup\",\"d2\",\"Both\",\"Trim\",\"Empty\",\"Bình\",\"Obj\",\"Npc\",\"Nested\",\"Old\",\"MapObj\",\"Missing\",\"\",null,5]},\"required_inputs\":[[\" a \",\"\",\"b\",\"a\",5,null],[{\"text\":\" t2 \",\"eventId\":\"e2\"},{\"fact\":\"f1\",\"id\":3},{\"value\":\"v1\",\"id\":\"e1\"},{\"text\":\"\",\"eventId\":\"x\"},{\"text\":\"t3\",\"eventId\":1},{\"text\":\"t1\",\"eventId\":\"e1\"},{\"text\":\"t4\",\"eventId\":\"e1\"},\"s1\"],\"bad\",null],\"snap_cases\":[[null,null,{}],[1,{\"snapshot\":{\"time\":\"08:00\",\"location\":\"X\"}},{}],[2,{\"date\":\"1\",\"time\":\"08:00\",\"location\":\"Chợ\",\"weather\":\"sun\",\"temperature\":20,\"presentCharacters\":[{\"characterId\":\"a\",\"name\":\" An \",\"stats\":{\"z\":1,\"a\":{\"d\":2,\"c\":3}}},{\"id\":5,\"name\":\"  \",\"stats\":\"bad\"},{\"characterId\":\"\",\"name\":\"\"},{\"name\":\"OnlyName\"},null,5],\"playerStats\":{\"hp\":3},\"personaStats\":{\"mp\":2},\"rulesetLive\":{\"pc\":{\"pools\":{\"hp\":3},\"tracks\":{\"t\":1},\"bad\":\"skip\",\"conditions\":null,\"wounds\":{\"a\":1}},\"empty\":{\"bad\":\"x\"},\"z\":{\"abilities\":{\"s\":2}},\"notobj\":5},\"rulesetClocks\":[{\"name\":\" C1 \",\"size\":\"4\",\"filled\":2},{\"name\":\"\",\"size\":1,\"filled\":1},{\"name\":\"Bad\",\"size\":\"x\",\"filled\":1},{\"name\":\"C2\",\"size\":-1,\"filled\":1},null],\"placeId\":\" p1 \",\"stateRevision\":3,\"clockMinutes\":\"12\",\"extra\":\"drop\"},{\"Chợ\":\"wrong\",\"p2\":\"P2\"}],[3,{\"date\":\"\",\"time\":null,\"location\":\" Bến \",\"playerStats\":[],\"rulesetLive\":{},\"rulesetClocks\":[]},{\"Bến\":\"\",\" bến \":\"p9\"}],[4,{\"location\":\"Village\",\"placeId\":\"  \",\"stateRevision\":\"x\",\"clockMinutes\":-1,\"presentCharacters\":[]},{\"Village\":\" v1 \",\"other\":\"v2\"}],[5,{\"location\":\"NoMap\"},{\"A\":\"1\"}]],\"f2_opts\":{\"placeIds\":{\"Bến\":\" p1 \",\"Bến Cũ\":\"p2\",\"Empty\":\"\"},\"f2\":{\"placeIds\":[{\"name\":\"Chợ\",\"id\":\"p3\"},{\"name\":\"Trùng\",\"id\":\"x1\"},{\"name\":\"Trùng\",\"id\":\"x2\"}],\"story\":{\"names\":{\"places\":{\"Đồi\":\"p4\",\"Amb\":\"a1\"}}},\"world\":{\"world\":{\"places\":[{\"name\":\"Amb\",\"id\":\"a2\"},{\"name\":\"Biển\",\"id\":\"p5 \"}]}},\"journal\":{\"where\":[\" Bến \",\"\",\"Chợ\",5],\"story\":[{\"flag\":\" q1 \",\"title\":\"Title1\",\"text\":\"Text1\",\"done\":true,\"progress\":{\"at\":2,\"goal\":5}},{\"id\":\"q2\",\"name\":\"Name2\",\"description\":\"Desc2\",\"progress\":{\"at\":2.5,\"goal\":5}},{\"flag\":\"q3\",\"progress\":{\"at\":1,\"goal\":0}},{\"flag\":\"\",\"title\":\"skip\"},null],\"clocks\":[{\"flag\":\" c1 \",\"title\":\"Clock1\",\"segments\":\"4\",\"filled\":\"2\",\"text\":\" t1 \",\"full\":true},{\"id\":\"c2\",\"name\":\"Name2\",\"segments\":3,\"filled\":5},{\"flag\":\"c3\",\"title\":\"NoSegs\",\"segments\":\"x\",\"filled\":1},{\"flag\":\"c4\",\"segments\":4,\"filled\":1,\"full\":true},{\"flag\":\"c5\",\"segments\":-1,\"filled\":1},null],\"ending\":{\"id\":\" end1 \",\"title\":\"End Title\",\"epilogue\":\"Epilogue\"}}},\"world\":{\"places\":{\"Bến\":\"p1\",\"Bến Cũ\":\"p2\",\"Special\":\"sp1\"}},\"story\":{\"names\":{\"places\":{\"Bến\":\"p1\",\"Bến Cũ\":\"p2\"}}}},\"f2_names\":[\"Bến\",\" bến \",\"Bến Cũ\",\"Chợ\",\"Trùng\",\"Đồi\",\"Amb\",\"Biển\",\"Special\",\"Village\",\"Empty\",\"\",\"\",null],\"f2_empty\":[{},{\"journal\":null,\"f2\":{\"journal\":{\"where\":[\"X\"]}}},{\"journal\":{\"journal\":{\"where\":[\"Y\"]}}},{\"journal\":{\"where\":[5,\" Z \"]}}],\"map_array\":[{\"messageId\":\"m1\",\"swipeIndex\":0,\"data\":1},{\"message\":\"m2\",\"swipe\":\"1\",\"data\":2},{\"source\":{\"message\":\"m3\",\"swipe\":2},\"data\":3},{\"messageId\":\"m1\",\"swipeIndex\":0,\"data\":4},{\"message\":\"m4\",\"swipe\":\"bad\",\"data\":5},null,5],\"map_obj\":{\"a\":{\"x\":1},\"b\":null,\"c\":5},\"snap_map_input\":[{\"messageId\":\"m1\",\"swipeIndex\":0,\"time\":\"08:00\",\"location\":\"A\",\"stateRevision\":2},{\"messageId\":\"m2\",\"swipeIndex\":1,\"time\":\"09:00\",\"location\":\"B\"},{\"messageId\":\"m3\",\"swipeIndex\":0,\"snapshot\":{\"time\":\"10:00\",\"location\":\"C\",\"presentCharacters\":[{\"name\":\"X\",\"characterId\":\"x\"}]}}],\"find_cases\":[[{\"source\":{\"message\":\"m1\",\"swipe\":0},\"blocks\":[]},[],{}],[{\"sources\":[{\"message\":\"m2\",\"swipe\":1},{\"message\":\"m1\",\"swipe\":0}],\"blocks\":[]},[{\"messageId\":\"no\",\"swipeIndex\":0}],{}],[{\"blocks\":[{\"source\":{\"message\":\"m3\",\"swipe\":0}}]},[],{}],[{\"source\":{\"message\":\"missing\",\"swipe\":0}},[{\"messageId\":\"m1\",\"swipeIndex\":0}],{}]],\"plain_inputs\":[{\"z\":1,\"a\":[1,{\"d\":2,\"c\":3},null],\"b\":null},[1,[2,[3,[4,[5,[6,[7,[8]]]]]]]],\"x\",null]}";
    static JsonNode N(string raw) => JsonNode.Parse(raw)!;
    static JsonObject O(string raw) => (JsonObject)JsonNode.Parse(raw)!;
    static JsonArray A(string raw) => (JsonArray)JsonNode.Parse(raw)!;
    static JsonObject Fixture() => O(FixtureJson);
    static void Same(JsonNode expected, JsonNode? actual) =>
        Assert.True(JsonNode.DeepEquals(expected, actual), $"{actual?.ToJsonString()}");

    static SceneLedgerContext MakeCtx(string hash, string msg, long swipe, long rev, double turn) => new()
    {
        ChatId = "chat1", MessageId = msg, SwipeIndex = swipe, Revision = rev, ContentHash = hash, Turn = turn,
        ResolveActorId = n => n == "An" ? "actor-an" : n == "Bình" ? "actor-binh" : null,
    };
    static JsonObject Brief(SceneLedgerContext? c)
    {
        if (c is null) return null!;
        var o = new JsonObject { ["messageId"] = c.MessageId, ["swipeIndex"] = c.SwipeIndex, ["revision"] = c.Revision, ["contentHash"] = c.ContentHash };
        if (c.Turn.HasValue) o["turn"] = JsonValue.Create(c.Turn.Value);
        return o;
    }
    static string? ResolveName(Func<string, string?> fn, JsonNode? nameNode)
    {
        if (nameNode is null) return null;
        if (nameNode is JsonValue sv && sv.TryGetValue<string>(out var s)) return fn(s);
        return null;
    }

    [Fact]
    public void ReceiptsAndContextsMatchNodeGolden()
    {
        var fixture = O(FixtureJson);
        var outputs = (JsonObject)fixture["outputs"]!;
        var ctxA = MakeCtx("A", "m1", 0, 4, 2);
        var ctxB = MakeCtx("B", "m2", 1, 5, 2);
        var ctxC = MakeCtx("C", "m3", 0, 6, 3);
        var ctxD = MakeCtx("D", "m4", 0, 7, 4);
        var contexts = new Dictionary<string, SceneLedgerContext> { ["m1:0"] = ctxA, ["m2:1"] = ctxB };
        var primary = new Dictionary<double, SceneLedgerContext> { [3] = ctxC, [4] = ctxD };
        var contextArr = new JsonArray();
        foreach (var rowNode in (JsonArray)fixture["ctx_cases"]!)
        {
            var row = (JsonObject)rowNode!;
            if (row["nullReceipt"]!.GetValue<bool>()) contextArr.Add(null);
            else
            {
                var hint = row["keyHint"] is null ? null : row["keyHint"]!.GetValue<string>();
                contextArr.Add(Brief(SceneLedgerCore.ContextForReceipt((JsonObject)row["receipt"]!, hint, contexts, primary)));
            }
        }
        Same(outputs["contexts"]!, contextArr);

        var looks = new JsonArray();
        foreach (var raw in (JsonArray)fixture["looks_inputs"]!) looks.Add(SceneLedgerCore.LooksLikeReceipt(raw));
        Same(outputs["looks"]!, looks);
        var flat = new JsonArray();
        foreach (var raw in (JsonArray)fixture["flat_inputs"]!)
        {
            var arr = new JsonArray();
            foreach (var entry in SceneLedgerCore.FlattenReceipts(raw))
            {
                var o = new JsonObject { ["receipt"] = entry.Receipt.DeepClone() };
                if (entry.KeyHint is not null) o["keyHint"] = entry.KeyHint;
                arr.Add(o);
            }
            flat.Add(arr);
        }
        Same(outputs["flat"]!, flat);
        var kinds = new JsonArray();
        foreach (var raw in (JsonArray)fixture["kind_inputs"]!)
        {
            var pair = (JsonArray)raw!;
            var rawKind = pair[0] is null ? null : pair[0]!.GetValue<string>();
            kinds.Add(SceneLedgerCore.MapReceiptKind(rawKind, pair[1] as JsonObject));
        }
        Same(outputs["kinds"]!, kinds);
        var secrets = new List<string>();
        SceneLedgerCore.CollectSecretStrings(fixture["secrets_input"], s => secrets.Add(s));
        Same(outputs["secrets"]!, new JsonArray(secrets.Select(s => (JsonNode?)s).ToArray()));

        var rctx = MakeCtx("R", "m1", 0, 4, 2);
        var rExcluded = new List<string>();
        rctx.AddExcluded = s => rExcluded.Add(s);
        var rctxs = new SceneLedgerContext[]
        {
            rctx, MakeCtx("R2", "m1", 0, 4, 2), MakeCtx("R3", "m1", 0, 4, 2), MakeCtx("R4", "m1", 0, 4, 2),
            MakeCtx("R5", "m1", 0, 4, 2), MakeCtx("R6", "m1", 0, 4, 2), MakeCtx("R7", "m1", 0, 4, 2),
        };
        var receiptInputs = (JsonArray)fixture["receipt_inputs"]!;
        var receiptOut = new JsonArray();
        for (var i = 0; i < receiptInputs.Count; i++)
            receiptOut.Add(SceneLedgerCore.ReceiptEventList((JsonObject)receiptInputs[i]!, rctxs[i], $"order-{i + 1}"));
        Same(outputs["receiptEvents"]!, receiptOut);
        Same(outputs["receiptExcluded"]!, new JsonArray(rExcluded.Select(s => (JsonNode?)s).ToArray()));
    }

    [Fact]
    public void KnowledgeThreadsResolverAndFactsMatchNodeGolden()
    {
        var fixture = O(FixtureJson);
        var outputs = (JsonObject)fixture["outputs"]!;
        var kStrings = new JsonArray();
        foreach (var raw in (JsonArray)fixture["k_strings"]!)
        {
            if (raw is null) kStrings.Add(new JsonArray());
            else kStrings.Add(new JsonArray(SceneLedgerCore.KnowledgeStrings((JsonObject)raw).Select(s => (JsonNode?)s).ToArray()));
        }
        var classify = new JsonArray();
        foreach (var raw in (JsonArray)fixture["k_classify_cases"]!)
        {
            var c = (JsonArray)raw!;
            var entry = c[0] as JsonObject;
            classify.Add(SceneLedgerCore.ClassifyKnowledge(entry, c[1]!.GetValue<bool>(), c[2]!.GetValue<string>()));
        }
        var allowed = new JsonArray();
        foreach (var raw in (JsonArray)fixture["k_allowed"]!)
        {
            var c = (JsonArray)raw!;
            allowed.Add(SceneLedgerCore.KnowledgeHolderAllowed(c[0]!.GetValue<string>(), c[1]!.GetValue<string>()));
        }
        var changes = new JsonArray();
        foreach (var raw in (JsonArray)fixture["k_changes"]!)
            changes.Add(SceneLedgerCore.KnowledgeChangeFrom((JsonObject)raw!));
        var knowledge = new JsonObject { ["strings"] = kStrings, ["classify"] = classify, ["holderAllowed"] = allowed, ["changeFrom"] = changes };
        Same(outputs["knowledge"]!, knowledge);

        var kExcluded = new List<string>();
        var procOut = new JsonArray();
        foreach (var raw in (JsonArray)fixture["k_proc_cases"]!)
        {
            var c = (JsonArray)raw!;
            procOut.Add(SceneLedgerCore.ProcessKnowledge(c[0], s => kExcluded.Add(s), c[1]!.GetValue<string>()));
        }
        Same(outputs["processKnowledge"]!, procOut);
        Same(outputs["knowledgeExcluded"]!, new JsonArray(kExcluded.Select(s => (JsonNode?)s).ToArray()));

        var tExcluded = new List<string>();
        var threads = new JsonArray();
        foreach (var raw in (JsonArray)fixture["thread_inputs"]!)
            threads.Add(SceneLedgerCore.ProcessThreads(raw, s => tExcluded.Add(s)));
        Same(outputs["threads"]!, threads);
        Same(outputs["threadExcluded"]!, new JsonArray(tExcluded.Select(s => (JsonNode?)s).ToArray()));

        var resolver = (JsonObject)fixture["resolver"]!;
        var snaps = (JsonArray)resolver["snapshots"]!;
        var r1 = SceneLedgerCore.ResolveCharacterResolver(snaps, resolver["people1"]);
        var r2 = SceneLedgerCore.ResolveCharacterResolver(snaps, resolver["people2"]);
        var r3 = SceneLedgerCore.ResolveCharacterResolver(new JsonArray(), resolver["people3"]);
        JsonArray ResolveAll(Func<string, string?> fn) =>
            new(((JsonArray)resolver["names"]!).Select(n => (JsonNode?)ResolveName(fn, n)).ToArray());
        var resolverOut = new JsonObject { ["one"] = ResolveAll(r1), ["two"] = ResolveAll(r2), ["three"] = ResolveAll(r3) };
        Same(outputs["resolver"]!, resolverOut);

        var required = new JsonArray();
        foreach (var raw in (JsonArray)fixture["required_inputs"]!)
            required.Add(SceneLedgerCore.NormalizeRequiredFacts(raw));
        Same(outputs["required"]!, required);
    }

    [Fact]
    public void SnapshotsF2MapFindAndPlainMatchNodeGolden()
    {
        var fixture = O(FixtureJson);
        var outputs = (JsonObject)fixture["outputs"]!;
        var snapsOut = new JsonArray();
        foreach (var raw in (JsonArray)fixture["snap_cases"]!)
        {
            var c = (JsonArray)raw!;
            var snap = SceneLedgerCore.SanitizeSnapshot(c[1], c[2] as JsonObject);
            snapsOut.Add(new JsonObject { ["k"] = c[0]?.DeepClone(), ["v"] = snap is null ? null : snap });
        }
        Same(outputs["snapshots"]!, snapsOut);

        var view = SceneLedgerCore.ResolveF2View((JsonObject)fixture["f2_opts"]!);
        var lookups = new JsonArray();
        foreach (var raw in ((JsonArray)fixture["f2_names"]!).Take(13))
            lookups.Add(view.PlaceIdByName(raw is null ? null : raw.GetValue<string>()));
        var f2Out = new JsonObject { ["placeIds"] = view.PlaceIds, ["lookups"] = lookups, ["journal"] = view.Journal ?? (JsonNode?)null };
        Same(outputs["f2"]!, f2Out);
        var f2Empty = (JsonArray)fixture["f2_empty"]!;
        var f2Actual = new JsonArray();
        var f2v0 = SceneLedgerCore.ResolveF2View((JsonObject)f2Empty[0]!);
        f2Actual.Add(f2v0.PlaceIds.DeepClone());
        f2Actual.Add(f2v0.Journal ?? (JsonNode?)null);
        for (var i = 1; i < f2Empty.Count; i++)
            f2Actual.Add(SceneLedgerCore.ResolveF2View((JsonObject)f2Empty[i]!).Journal ?? (JsonNode?)null);
        Same(outputs["f2Empty"]!, f2Actual);

        JsonObject MapAsJson(Dictionary<string, JsonNode?> map)
        {
            var keys = new JsonArray();
            var values = new JsonArray();
            foreach (var pair in map) { keys.Add(pair.Key); values.Add(pair.Value?.DeepClone()); }
            return new JsonObject { ["keys"] = keys, ["values"] = values };
        }
        var mapOut = new JsonArray
        {
            MapAsJson(SceneLedgerCore.NormalizeMap(null)),
            MapAsJson(SceneLedgerCore.NormalizeMap(fixture["map_array"])),
            MapAsJson(SceneLedgerCore.NormalizeMap(fixture["map_obj"])),
        };
        Same(outputs["map"]!, mapOut);

        var snapMap = SceneLedgerCore.NormalizeMap(fixture["snap_map_input"]);
        var findCases = (JsonArray)fixture["find_cases"]!;
        var findOut = new JsonArray();
        for (var i = 0; i < findCases.Count; i++)
        {
            var c = (JsonArray)findCases[i]!;
            var placeMap = i == 0 ? O("""{"A":"pa"}""") : c[2] as JsonObject;
            var hit = SceneLedgerCore.FindSnapshotForTurn(c[0], snapMap, c[1], placeMap);
            findOut.Add(hit is null ? null : new JsonObject { ["snapshot"] = hit.Snapshot, ["source"] = hit.Source });
        }
        Assert.Null(SceneLedgerCore.FindSnapshotForTurn((JsonObject)((JsonArray)findCases[0]!)[0]!, SceneLedgerCore.NormalizeMap(O("""{"m1:0":null}""")), new JsonArray(), new JsonObject()));
        findOut.Add(null);
        Same(outputs["findSnap"]!, findOut);

        var plain = new JsonArray();
        foreach (var raw in (JsonArray)fixture["plain_inputs"]!)
            plain.Add(SceneLedgerCore.SanitizePlainFixture(raw));
        Same(outputs["plain"]!, plain);
    }
}
