using System.Text.Json.Nodes;
using FusionRpg.Core.Content;
using Xunit;

namespace FusionRpg.Core.Tests.Content;

public class WorldForgePackageCoreTests
{
    static readonly string TemplateJson = "{\"templateVersion\":3,\"generatorVersion\":\"wfe-template-1\",\"kit\":\"invent\",\"seed\":\"seed-1\",\"sourceMode\":\"invent\",\"horizon\":3,\"canonDigest\":null,\"brief\":{\"name\":\"Vùng Thử\",\"player\":\"An\",\"description\":\"\",\"genre\":\"Kỳ ảo\",\"world\":\"\",\"places\":[\"Bến\",\"Chợ\"],\"cast\":[{\"name\":\"Bình\",\"description\":\"Thợ\"}],\"tension\":\"\",\"opening\":\"\"},\"world\":{\"name\":\"Vùng Thử\",\"genre\":\"Kỳ ảo\",\"overview\":\"\",\"places\":[{\"id\":\"brief_place_0\",\"name\":\"Bến\",\"kind\":\"place\",\"source\":\"brief\"},{\"id\":\"brief_place_1\",\"name\":\"Chợ\",\"kind\":\"place\",\"source\":\"brief\"},{\"id\":\"place_0\",\"name\":\"Đèn Cũ\",\"kind\":\"place\",\"source\":\"worldgen\"},{\"id\":\"place_1\",\"name\":\"Bến Gãy\",\"kind\":\"place\",\"source\":\"worldgen\"},{\"id\":\"place_2\",\"name\":\"Hang Rỗng\",\"kind\":\"place\",\"source\":\"worldgen\"}],\"actors\":[{\"id\":\"brief_actor_0\",\"name\":\"Bình\",\"role\":\"Thợ\",\"source\":\"brief\"},{\"id\":\"actor_0\",\"name\":\"Bà Tư\",\"role\":\"người trong vùng\",\"source\":\"worldgen\"},{\"id\":\"actor_1\",\"name\":\"Sư Phong\",\"role\":\"người trong vùng\",\"source\":\"worldgen\"},{\"id\":\"actor_2\",\"name\":\"Ông Địa\",\"role\":\"người trong vùng\",\"source\":\"worldgen\"}],\"factions\":[{\"id\":\"faction_0\",\"name\":\"Phường Chài\",\"kind\":\"faction\",\"source\":\"worldgen\"},{\"id\":\"faction_1\",\"name\":\"Tuần Duyên\",\"kind\":\"faction\",\"source\":\"worldgen\"}]},\"historySkeleton\":[{\"id\":\"wh_0\",\"atChapter\":1,\"key\":\"thành lập\",\"outcome\":\"Những người đầu tiên dựng Đèn Cũ.\",\"fixed\":false,\"source\":\"worldgen\"},{\"id\":\"wh_1\",\"atChapter\":2,\"key\":\"chia rẽ\",\"outcome\":\"Phường Chài tách khỏi Tuần Duyên.\",\"fixed\":false,\"source\":\"worldgen\"},{\"id\":\"wh_2\",\"atChapter\":3,\"key\":\"tai ương\",\"outcome\":\"Một trận bão lớn đổi chủ Bến Gãy.\",\"fixed\":false,\"source\":\"worldgen\"}],\"needsSkeleton\":[{\"personId\":\"brief_actor_0\",\"eat\":80,\"rest\":70,\"workQueue\":[{\"stepId\":\"work_0\",\"op\":\"work\",\"placeId\":\"brief_place_0\",\"dueDay\":3,\"causeRef\":\"history:wh_0\"}]},{\"personId\":\"actor_0\",\"eat\":80,\"rest\":70,\"workQueue\":[{\"stepId\":\"work_1\",\"op\":\"work\",\"placeId\":\"brief_place_1\",\"dueDay\":4,\"causeRef\":\"history:wh_1\"}]},{\"personId\":\"actor_1\",\"eat\":80,\"rest\":70,\"workQueue\":[{\"stepId\":\"work_2\",\"op\":\"work\",\"placeId\":\"place_0\",\"dueDay\":5,\"causeRef\":\"history:wh_2\"}]},{\"personId\":\"actor_2\",\"eat\":80,\"rest\":70,\"workQueue\":[{\"stepId\":\"work_3\",\"op\":\"work\",\"placeId\":\"place_1\",\"dueDay\":6,\"causeRef\":\"actor:actor_2\"}]}],\"localEnvSkeleton\":{\"weather\":\"mưa phùn\",\"cells\":[{\"x\":0,\"y\":0,\"material\":\"gỗ\",\"burnable\":true,\"fire\":1},{\"x\":1,\"y\":0,\"material\":\"gỗ\",\"burnable\":true},{\"x\":2,\"y\":0,\"material\":\"đá\",\"burnable\":false},{\"x\":0,\"y\":1,\"material\":\"nước\",\"water\":1}]},\"productionSkeleton\":[{\"id\":\"prod_0\",\"placeId\":\"brief_place_0\",\"good\":\"thực phẩm\",\"perDay\":2,\"store\":10,\"cap\":100,\"route\":{\"id\":\"caravan_0\",\"toPlaceId\":\"brief_place_1\",\"good\":\"cá khô\",\"amount\":5,\"days\":2,\"progress\":0,\"transferId\":\"transfer_0\",\"authorityRef\":\"history:wh_0\",\"status\":\"running\"}},{\"id\":\"prod_1\",\"placeId\":\"brief_place_1\",\"good\":\"vật liệu\",\"perDay\":2,\"store\":10,\"cap\":100},{\"id\":\"prod_2\",\"placeId\":\"place_0\",\"good\":\"đồ dùng\",\"perDay\":2,\"store\":10,\"cap\":100}],\"slots\":{\"grievances\":{\"cap\":6,\"required\":[\"byId\",\"againstId\",\"motive\",\"issue\",\"causeRef\",\"demand\",\"severity\"]},\"warCauses\":{\"cap\":3,\"required\":[\"grievanceRefs\",\"aggressorId\",\"defenderId\",\"aim\",\"declaredByRef\",\"sustainDays\"]},\"authorities\":{\"cap\":6,\"required\":[\"factionId\",\"scope\",\"grantedByRef\",\"causeRef\",\"enforcerRef\"]},\"enforcers\":{\"cap\":6,\"required\":[\"id\",\"kind\",\"capacity\",\"loyalty\"]},\"norms\":{\"cap\":5,\"required\":[\"id\",\"scope\",\"rule\",\"causeRef\"]},\"bottlenecks\":{\"cap\":5,\"required\":[\"id\",\"placeId\",\"good\",\"demand\",\"supply\"]},\"seeds\":{\"cap\":5,\"required\":[\"id\",\"kind\",\"plantedAtDay\",\"dueAtDay\",\"payoffRef\",\"audience\"]},\"causalLinks\":{\"cap\":8,\"required\":[\"from\",\"to\",\"why\"]}},\"recipeDigest\":\"034197955ddf52226fc17ea75274e684d45fbe83281a2a927f7e8390f865dc40\"}";
    static readonly string EnrichmentJson = "{\"grievances\":[],\"items\":[{\"id\":\"it1\",\"name\":\"Đèn\",\"description\":\"Sáng\"}],\"needs\":[{\"id\":\"food\",\"label\":\"Lương\",\"value\":5,\"max\":10}]}";
    static readonly string JournalJson = "[{\"seq\":1,\"decision\":\"a\"},{\"seq\":2,\"decision\":\"b\"},{\"seq\":4,\"decision\":\"d\"}]";
    static readonly string PackageJson = "{\"schemaVersion\":2,\"templateVersion\":3,\"recipeDigest\":\"034197955ddf52226fc17ea75274e684d45fbe83281a2a927f7e8390f865dc40\",\"canonDigest\":null,\"template\":{\"templateVersion\":3,\"generatorVersion\":\"wfe-template-1\",\"kit\":\"invent\",\"seed\":\"seed-1\",\"sourceMode\":\"invent\",\"horizon\":3,\"canonDigest\":null,\"brief\":{\"name\":\"Vùng Thử\",\"player\":\"An\",\"description\":\"\",\"genre\":\"Kỳ ảo\",\"world\":\"\",\"places\":[\"Bến\",\"Chợ\"],\"cast\":[{\"name\":\"Bình\",\"description\":\"Thợ\"}],\"tension\":\"\",\"opening\":\"\"},\"world\":{\"name\":\"Vùng Thử\",\"genre\":\"Kỳ ảo\",\"overview\":\"\",\"places\":[{\"id\":\"brief_place_0\",\"name\":\"Bến\",\"kind\":\"place\",\"source\":\"brief\"},{\"id\":\"brief_place_1\",\"name\":\"Chợ\",\"kind\":\"place\",\"source\":\"brief\"},{\"id\":\"place_0\",\"name\":\"Đèn Cũ\",\"kind\":\"place\",\"source\":\"worldgen\"},{\"id\":\"place_1\",\"name\":\"Bến Gãy\",\"kind\":\"place\",\"source\":\"worldgen\"},{\"id\":\"place_2\",\"name\":\"Hang Rỗng\",\"kind\":\"place\",\"source\":\"worldgen\"}],\"actors\":[{\"id\":\"brief_actor_0\",\"name\":\"Bình\",\"role\":\"Thợ\",\"source\":\"brief\"},{\"id\":\"actor_0\",\"name\":\"Bà Tư\",\"role\":\"người trong vùng\",\"source\":\"worldgen\"},{\"id\":\"actor_1\",\"name\":\"Sư Phong\",\"role\":\"người trong vùng\",\"source\":\"worldgen\"},{\"id\":\"actor_2\",\"name\":\"Ông Địa\",\"role\":\"người trong vùng\",\"source\":\"worldgen\"}],\"factions\":[{\"id\":\"faction_0\",\"name\":\"Phường Chài\",\"kind\":\"faction\",\"source\":\"worldgen\"},{\"id\":\"faction_1\",\"name\":\"Tuần Duyên\",\"kind\":\"faction\",\"source\":\"worldgen\"}]},\"historySkeleton\":[{\"id\":\"wh_0\",\"atChapter\":1,\"key\":\"thành lập\",\"outcome\":\"Những người đầu tiên dựng Đèn Cũ.\",\"fixed\":false,\"source\":\"worldgen\"},{\"id\":\"wh_1\",\"atChapter\":2,\"key\":\"chia rẽ\",\"outcome\":\"Phường Chài tách khỏi Tuần Duyên.\",\"fixed\":false,\"source\":\"worldgen\"},{\"id\":\"wh_2\",\"atChapter\":3,\"key\":\"tai ương\",\"outcome\":\"Một trận bão lớn đổi chủ Bến Gãy.\",\"fixed\":false,\"source\":\"worldgen\"}],\"needsSkeleton\":[{\"personId\":\"brief_actor_0\",\"eat\":80,\"rest\":70,\"workQueue\":[{\"stepId\":\"work_0\",\"op\":\"work\",\"placeId\":\"brief_place_0\",\"dueDay\":3,\"causeRef\":\"history:wh_0\"}]},{\"personId\":\"actor_0\",\"eat\":80,\"rest\":70,\"workQueue\":[{\"stepId\":\"work_1\",\"op\":\"work\",\"placeId\":\"brief_place_1\",\"dueDay\":4,\"causeRef\":\"history:wh_1\"}]},{\"personId\":\"actor_1\",\"eat\":80,\"rest\":70,\"workQueue\":[{\"stepId\":\"work_2\",\"op\":\"work\",\"placeId\":\"place_0\",\"dueDay\":5,\"causeRef\":\"history:wh_2\"}]},{\"personId\":\"actor_2\",\"eat\":80,\"rest\":70,\"workQueue\":[{\"stepId\":\"work_3\",\"op\":\"work\",\"placeId\":\"place_1\",\"dueDay\":6,\"causeRef\":\"actor:actor_2\"}]}],\"localEnvSkeleton\":{\"weather\":\"mưa phùn\",\"cells\":[{\"x\":0,\"y\":0,\"material\":\"gỗ\",\"burnable\":true,\"fire\":1},{\"x\":1,\"y\":0,\"material\":\"gỗ\",\"burnable\":true},{\"x\":2,\"y\":0,\"material\":\"đá\",\"burnable\":false},{\"x\":0,\"y\":1,\"material\":\"nước\",\"water\":1}]},\"productionSkeleton\":[{\"id\":\"prod_0\",\"placeId\":\"brief_place_0\",\"good\":\"thực phẩm\",\"perDay\":2,\"store\":10,\"cap\":100,\"route\":{\"id\":\"caravan_0\",\"toPlaceId\":\"brief_place_1\",\"good\":\"cá khô\",\"amount\":5,\"days\":2,\"progress\":0,\"transferId\":\"transfer_0\",\"authorityRef\":\"history:wh_0\",\"status\":\"running\"}},{\"id\":\"prod_1\",\"placeId\":\"brief_place_1\",\"good\":\"vật liệu\",\"perDay\":2,\"store\":10,\"cap\":100},{\"id\":\"prod_2\",\"placeId\":\"place_0\",\"good\":\"đồ dùng\",\"perDay\":2,\"store\":10,\"cap\":100}],\"slots\":{\"grievances\":{\"cap\":6,\"required\":[\"byId\",\"againstId\",\"motive\",\"issue\",\"causeRef\",\"demand\",\"severity\"]},\"warCauses\":{\"cap\":3,\"required\":[\"grievanceRefs\",\"aggressorId\",\"defenderId\",\"aim\",\"declaredByRef\",\"sustainDays\"]},\"authorities\":{\"cap\":6,\"required\":[\"factionId\",\"scope\",\"grantedByRef\",\"causeRef\",\"enforcerRef\"]},\"enforcers\":{\"cap\":6,\"required\":[\"id\",\"kind\",\"capacity\",\"loyalty\"]},\"norms\":{\"cap\":5,\"required\":[\"id\",\"scope\",\"rule\",\"causeRef\"]},\"bottlenecks\":{\"cap\":5,\"required\":[\"id\",\"placeId\",\"good\",\"demand\",\"supply\"]},\"seeds\":{\"cap\":5,\"required\":[\"id\",\"kind\",\"plantedAtDay\",\"dueAtDay\",\"payoffRef\",\"audience\"]},\"causalLinks\":{\"cap\":8,\"required\":[\"from\",\"to\",\"why\"]}},\"recipeDigest\":\"034197955ddf52226fc17ea75274e684d45fbe83281a2a927f7e8390f865dc40\"},\"enrichment\":{\"grievances\":[],\"items\":[{\"id\":\"it1\",\"name\":\"Đèn\",\"description\":\"Sáng\"}],\"needs\":[{\"id\":\"food\",\"label\":\"Lương\",\"value\":5,\"max\":10}]},\"decisionJournal\":[{\"seq\":1,\"decision\":\"a\"},{\"seq\":2,\"decision\":\"b\"},{\"seq\":4,\"decision\":\"d\"}],\"enrichmentDigest\":\"cd8ad99ce732d3f523153748359c411628806635d28071d4da9110208a238da1\",\"journalDigest\":\"98c6058a6f34c4b4363ac27f19eb438fbcea8d70e62712313b5aefa4c5853ec7\",\"finalDigest\":\"c23a89ba5ae374c248605057092d04a576aa9d843387192ad9f927ae93990ede\"}";
    static readonly string RollbackJson = "{\"changed\":true,\"pkg\":{\"schemaVersion\":2,\"templateVersion\":3,\"recipeDigest\":\"034197955ddf52226fc17ea75274e684d45fbe83281a2a927f7e8390f865dc40\",\"canonDigest\":null,\"template\":{\"templateVersion\":3,\"generatorVersion\":\"wfe-template-1\",\"kit\":\"invent\",\"seed\":\"seed-1\",\"sourceMode\":\"invent\",\"horizon\":3,\"canonDigest\":null,\"brief\":{\"name\":\"Vùng Thử\",\"player\":\"An\",\"description\":\"\",\"genre\":\"Kỳ ảo\",\"world\":\"\",\"places\":[\"Bến\",\"Chợ\"],\"cast\":[{\"name\":\"Bình\",\"description\":\"Thợ\"}],\"tension\":\"\",\"opening\":\"\"},\"world\":{\"name\":\"Vùng Thử\",\"genre\":\"Kỳ ảo\",\"overview\":\"\",\"places\":[{\"id\":\"brief_place_0\",\"name\":\"Bến\",\"kind\":\"place\",\"source\":\"brief\"},{\"id\":\"brief_place_1\",\"name\":\"Chợ\",\"kind\":\"place\",\"source\":\"brief\"},{\"id\":\"place_0\",\"name\":\"Đèn Cũ\",\"kind\":\"place\",\"source\":\"worldgen\"},{\"id\":\"place_1\",\"name\":\"Bến Gãy\",\"kind\":\"place\",\"source\":\"worldgen\"},{\"id\":\"place_2\",\"name\":\"Hang Rỗng\",\"kind\":\"place\",\"source\":\"worldgen\"}],\"actors\":[{\"id\":\"brief_actor_0\",\"name\":\"Bình\",\"role\":\"Thợ\",\"source\":\"brief\"},{\"id\":\"actor_0\",\"name\":\"Bà Tư\",\"role\":\"người trong vùng\",\"source\":\"worldgen\"},{\"id\":\"actor_1\",\"name\":\"Sư Phong\",\"role\":\"người trong vùng\",\"source\":\"worldgen\"},{\"id\":\"actor_2\",\"name\":\"Ông Địa\",\"role\":\"người trong vùng\",\"source\":\"worldgen\"}],\"factions\":[{\"id\":\"faction_0\",\"name\":\"Phường Chài\",\"kind\":\"faction\",\"source\":\"worldgen\"},{\"id\":\"faction_1\",\"name\":\"Tuần Duyên\",\"kind\":\"faction\",\"source\":\"worldgen\"}]},\"historySkeleton\":[{\"id\":\"wh_0\",\"atChapter\":1,\"key\":\"thành lập\",\"outcome\":\"Những người đầu tiên dựng Đèn Cũ.\",\"fixed\":false,\"source\":\"worldgen\"},{\"id\":\"wh_1\",\"atChapter\":2,\"key\":\"chia rẽ\",\"outcome\":\"Phường Chài tách khỏi Tuần Duyên.\",\"fixed\":false,\"source\":\"worldgen\"},{\"id\":\"wh_2\",\"atChapter\":3,\"key\":\"tai ương\",\"outcome\":\"Một trận bão lớn đổi chủ Bến Gãy.\",\"fixed\":false,\"source\":\"worldgen\"}],\"needsSkeleton\":[{\"personId\":\"brief_actor_0\",\"eat\":80,\"rest\":70,\"workQueue\":[{\"stepId\":\"work_0\",\"op\":\"work\",\"placeId\":\"brief_place_0\",\"dueDay\":3,\"causeRef\":\"history:wh_0\"}]},{\"personId\":\"actor_0\",\"eat\":80,\"rest\":70,\"workQueue\":[{\"stepId\":\"work_1\",\"op\":\"work\",\"placeId\":\"brief_place_1\",\"dueDay\":4,\"causeRef\":\"history:wh_1\"}]},{\"personId\":\"actor_1\",\"eat\":80,\"rest\":70,\"workQueue\":[{\"stepId\":\"work_2\",\"op\":\"work\",\"placeId\":\"place_0\",\"dueDay\":5,\"causeRef\":\"history:wh_2\"}]},{\"personId\":\"actor_2\",\"eat\":80,\"rest\":70,\"workQueue\":[{\"stepId\":\"work_3\",\"op\":\"work\",\"placeId\":\"place_1\",\"dueDay\":6,\"causeRef\":\"actor:actor_2\"}]}],\"localEnvSkeleton\":{\"weather\":\"mưa phùn\",\"cells\":[{\"x\":0,\"y\":0,\"material\":\"gỗ\",\"burnable\":true,\"fire\":1},{\"x\":1,\"y\":0,\"material\":\"gỗ\",\"burnable\":true},{\"x\":2,\"y\":0,\"material\":\"đá\",\"burnable\":false},{\"x\":0,\"y\":1,\"material\":\"nước\",\"water\":1}]},\"productionSkeleton\":[{\"id\":\"prod_0\",\"placeId\":\"brief_place_0\",\"good\":\"thực phẩm\",\"perDay\":2,\"store\":10,\"cap\":100,\"route\":{\"id\":\"caravan_0\",\"toPlaceId\":\"brief_place_1\",\"good\":\"cá khô\",\"amount\":5,\"days\":2,\"progress\":0,\"transferId\":\"transfer_0\",\"authorityRef\":\"history:wh_0\",\"status\":\"running\"}},{\"id\":\"prod_1\",\"placeId\":\"brief_place_1\",\"good\":\"vật liệu\",\"perDay\":2,\"store\":10,\"cap\":100},{\"id\":\"prod_2\",\"placeId\":\"place_0\",\"good\":\"đồ dùng\",\"perDay\":2,\"store\":10,\"cap\":100}],\"slots\":{\"grievances\":{\"cap\":6,\"required\":[\"byId\",\"againstId\",\"motive\",\"issue\",\"causeRef\",\"demand\",\"severity\"]},\"warCauses\":{\"cap\":3,\"required\":[\"grievanceRefs\",\"aggressorId\",\"defenderId\",\"aim\",\"declaredByRef\",\"sustainDays\"]},\"authorities\":{\"cap\":6,\"required\":[\"factionId\",\"scope\",\"grantedByRef\",\"causeRef\",\"enforcerRef\"]},\"enforcers\":{\"cap\":6,\"required\":[\"id\",\"kind\",\"capacity\",\"loyalty\"]},\"norms\":{\"cap\":5,\"required\":[\"id\",\"scope\",\"rule\",\"causeRef\"]},\"bottlenecks\":{\"cap\":5,\"required\":[\"id\",\"placeId\",\"good\",\"demand\",\"supply\"]},\"seeds\":{\"cap\":5,\"required\":[\"id\",\"kind\",\"plantedAtDay\",\"dueAtDay\",\"payoffRef\",\"audience\"]},\"causalLinks\":{\"cap\":8,\"required\":[\"from\",\"to\",\"why\"]}},\"recipeDigest\":\"034197955ddf52226fc17ea75274e684d45fbe83281a2a927f7e8390f865dc40\"},\"enrichment\":{\"grievances\":[],\"items\":[{\"id\":\"it1\",\"name\":\"Đèn\",\"description\":\"Sáng\"}],\"needs\":[{\"id\":\"food\",\"label\":\"Lương\",\"value\":5,\"max\":10}]},\"decisionJournal\":[{\"seq\":1,\"decision\":\"a\"},{\"seq\":2,\"decision\":\"b\"}],\"enrichmentDigest\":\"cd8ad99ce732d3f523153748359c411628806635d28071d4da9110208a238da1\",\"journalDigest\":\"eff3abdf2687044151b319404bc78cff2583fda975634a9486a898f15a9a8ae6\",\"finalDigest\":\"6af4db2530462d6a763368509ed3e8d15ef7a28b44a241860c8dd0108956ccf9\"}}";
    static readonly string[] StableRaw = new[]
    {
        "null",
        "true",
        "1",
        "1.5",
        "\"a\\\"b\"",
        "[]",
        "[1,{\"b\":2,\"a\":1}]",
        "{\"z\":1,\"a\":[true,null,\"é\"],\"n\":{\"y\":2,\"x\":1}}",
        "{\"b\":1,\"a\":2}",
    };
    static readonly string[] StableExpected = new[]
    {
        "null",
        "true",
        "1",
        "1.5",
        "\"a\\\"b\"",
        "[]",
        "[1,{\"a\":1,\"b\":2}]",
        "{\"a\":[true,null,\"é\"],\"n\":{\"x\":1,\"y\":2},\"z\":1}",
        "{\"a\":2,\"b\":1}",
    };
    static readonly string[] LegacyExpected = new[]
    {
        "d2d04f356369677ddeca1f430123a9f1c8959cd54f639b5cf00a0b74d7a07153",
        "10dbb69e1b939fb232beaa892bff9cd462c5d8059fce54256e090d6babf83889",
        "530345e1aab18770339ab67f505d0c0d82734bbe71bf1bed9b04d802aa773d15",
        "25041b8b85d534a2bd740e727391b3d8a31dfcbf67ffe39ca9299b37c381346b",
        "47012af2f7cfd0cda68ce2712c5c075e4cbc91b64cb8a0e8c7c24e40d611871d",
        "af9dc53a7b2ab290bd72a9f3efe153f03921aa200343474711a3fe920a8f1730",
        "4e11b384db1d00b1479aac6ce9d2dc927ba0ca50ce3e3cc1f4c942d97d6ad302",
    };
    static readonly string[] ValidateExpected = new[]
    {
        "[{\"path\":\"/\",\"code\":\"not_object\",\"message\":\"Package phải là object.\"}]",
        "[]",
        "[{\"path\":\"/schemaVersion\",\"code\":\"version\",\"message\":\"schemaVersion phải là 1 hoặc 2.\"}]",
        "[{\"path\":\"/finalDigest\",\"code\":\"digest\",\"message\":\"finalDigest phải là sha256 hex.\"},{\"path\":\"/finalDigest\",\"code\":\"digest_mismatch\",\"message\":\"finalDigest không khớp nội dung package.\"}]",
        "[{\"path\":\"/enrichmentDigest\",\"code\":\"digest_mismatch\",\"message\":\"enrichmentDigest không khớp nội dung.\"},{\"path\":\"/finalDigest\",\"code\":\"digest_mismatch\",\"message\":\"finalDigest không khớp nội dung package.\"}]",
        "[{\"path\":\"/template/recipeDigest\",\"code\":\"digest_mismatch\",\"message\":\"recipeDigest không khớp nội dung template (kể cả khi trường bị xoá).\"}]",
        "[{\"path\":\"/template/recipeDigest\",\"code\":\"digest_mismatch\",\"message\":\"recipeDigest không khớp nội dung template (kể cả khi trường bị xoá).\"},{\"path\":\"/finalDigest\",\"code\":\"digest_mismatch\",\"message\":\"finalDigest không khớp nội dung package.\"}]",
        "[{\"path\":\"/enrichmentDigest\",\"code\":\"digest_mismatch\",\"message\":\"enrichmentDigest không khớp nội dung.\"},{\"path\":\"/journalDigest\",\"code\":\"digest_mismatch\",\"message\":\"journalDigest không khớp nội dung.\"},{\"path\":\"/finalDigest\",\"code\":\"digest_mismatch\",\"message\":\"finalDigest không khớp nội dung package.\"}]",
        "[{\"path\":\"/schemaVersion\",\"code\":\"version\",\"message\":\"schemaVersion phải là 1 hoặc 2.\"},{\"path\":\"/templateVersion\",\"code\":\"version\",\"message\":\"templateVersion phải là 2 (legacy) hoặc 3.\"},{\"path\":\"/recipeDigest\",\"code\":\"digest\",\"message\":\"recipeDigest phải là sha256 hex.\"},{\"path\":\"/enrichmentDigest\",\"code\":\"digest\",\"message\":\"enrichmentDigest phải là sha256 hex.\"},{\"path\":\"/journalDigest\",\"code\":\"digest\",\"message\":\"journalDigest phải là sha256 hex.\"},{\"path\":\"/finalDigest\",\"code\":\"digest\",\"message\":\"finalDigest phải là sha256 hex.\"},{\"path\":\"/template\",\"code\":\"missing\",\"message\":\"Thiếu template T1.\"},{\"path\":\"/enrichment\",\"code\":\"type\",\"message\":\"enrichment phải là object hoặc null.\"},{\"path\":\"/decisionJournal\",\"code\":\"type\",\"message\":\"decisionJournal phải là mảng.\"}]",
    };
    static readonly string[] CompletenessExpected = new[]
    {
        "[\"grievances\",\"warCauses\",\"authorities\",\"enforcers\",\"norms\",\"bottlenecks\",\"seeds\",\"recipes\",\"environment\"]",
        "[\"places\",\"actors\",\"factions\",\"history\",\"grievances\",\"warCauses\",\"authorities\",\"enforcers\",\"norms\",\"bottlenecks\",\"seeds\",\"items\",\"recipes\",\"needs\",\"environment\",\"production\"]",
        "[]",
    };
    static readonly string[] DiffExpected = new[]
    {
        "{\"added\":[],\"removed\":[],\"changed\":[],\"counts\":{\"added\":0,\"removed\":0,\"changed\":0}}",
        "{\"added\":[\"b/e\",\"x/0\",\"x/1\"],\"removed\":[\"b/d\"],\"changed\":[\"b/c\"],\"counts\":{\"added\":3,\"removed\":1,\"changed\":1}}",
        "{\"added\":[],\"removed\":[],\"changed\":[\"1\"],\"counts\":{\"added\":0,\"removed\":0,\"changed\":1}}",
        "{\"added\":[],\"removed\":[],\"changed\":[\"a~1b/c~0d\"],\"counts\":{\"added\":0,\"removed\":0,\"changed\":1}}",
    };

    static JsonNode? N(string raw) => JsonNode.Parse(raw);
    static JsonObject O(string raw) => (JsonObject)JsonNode.Parse(raw)!;
    static void Same(string expected, JsonNode actual) => Assert.True(JsonNode.DeepEquals(N(expected), actual), $"{expected} != {actual.ToJsonString()}");

    static JsonObject Template() => O(TemplateJson);
    static JsonObject Enrichment() => O(EnrichmentJson);
    static JsonArray Journal() => (JsonArray)N(JournalJson)!;
    static JsonObject Pkg() => O(PackageJson);

    [Fact]
    public void StableAndTemplateDigestsMatchGolden()
    {
        for (var i = 0; i < StableRaw.Length; i++)
            Assert.Equal(StableExpected[i], WorldForgeStableCore.Stable(N(StableRaw[i])));
        var template = Template();
        Assert.Equal("034197955ddf52226fc17ea75274e684d45fbe83281a2a927f7e8390f865dc40", WorldForgeStableCore.TemplateDigest(template));
        var legacy = WorldForgeStableCore.TemplateDigestLegacyVariants(template);
        for (var i = 0; i < LegacyExpected.Length; i++)
            Assert.Equal(LegacyExpected[i], legacy[i]!.GetValue<string>());
    }

    [Fact]
    public void PackageBuildValidateCompletenessRollbackAndDiffMatchGolden()
    {
        var template = Template();
        var pkg = WorldForgePackageCore.BuildPackage(template, Enrichment(), Journal());
        Same(PackageJson, pkg);
        Assert.Equal("c23a89ba5ae374c248605057092d04a576aa9d843387192ad9f927ae93990ede", WorldForgePackageCore.RecomputeFinalDigest(Pkg()));

        var validateActual = new JsonArray
        {
            WorldForgePackageCore.ValidatePackage(null),
            WorldForgePackageCore.ValidatePackage(Pkg()),
        };
        var p3 = Pkg(); p3["schemaVersion"] = 3;
        validateActual.Add(WorldForgePackageCore.ValidatePackage(p3));
        var p4 = Pkg(); p4["finalDigest"] = "bad";
        validateActual.Add(WorldForgePackageCore.ValidatePackage(p4));
        var p5 = Pkg(); p5["enrichmentDigest"] = new string('0', 64);
        validateActual.Add(WorldForgePackageCore.ValidatePackage(p5));
        var p6 = Pkg(); ((JsonObject)p6["template"]!)["recipeDigest"] = new string('0', 64);
        validateActual.Add(WorldForgePackageCore.ValidatePackage(p6));
        var p7 = Pkg(); p7["templateVersion"] = 2; p7["recipeDigest"] = "d2d04f356369677ddeca1f430123a9f1c8959cd54f639b5cf00a0b74d7a07153"; p7["template2"] = null;
        ((JsonObject)p7["template"]!)["templateVersion"] = 2;
        validateActual.Add(WorldForgePackageCore.ValidatePackage(p7));
        validateActual.Add(WorldForgePackageCore.ValidatePackage(N("""{"schemaVersion":1,"templateVersion":3,"recipeDigest":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa","enrichmentDigest":"bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb","journalDigest":"cccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccc","finalDigest":"dddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddd","template":{"recipeDigest":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"},"enrichment":null,"decisionJournal":[]}""")));
        validateActual.Add(WorldForgePackageCore.ValidatePackage(N("{}")));
        for (var i = 0; i < ValidateExpected.Length; i++)
            Same(ValidateExpected[i], validateActual[i]!);

        var completeness = WorldForgePackageCore.WorldCompleteness(Pkg());
        Same(CompletenessExpected[0], new JsonArray(completeness.Select(x => (JsonNode?)x).ToArray()));
        var emptyCompleteness = WorldForgePackageCore.WorldCompleteness(new JsonObject());
        Same(CompletenessExpected[1], new JsonArray(emptyCompleteness.Select(x => (JsonNode?)x).ToArray()));
        var full = N("""{"template":{"world":{"places":[1],"actors":[1],"factions":[1],"overview":"s"},"historySkeleton":[1],"needsSkeleton":[1],"productionSkeleton":[1]},"enrichment":{"grievances":[1],"warCauses":[1],"authorities":[1],"enforcers":[1],"norms":[1],"bottlenecks":[1],"seeds":[1],"items":[1],"recipes":[1],"environment":{"biome":"grass","summary":"s"}}}""");
        Same(CompletenessExpected[2], new JsonArray(WorldForgePackageCore.WorldCompleteness(full).Select(x => (JsonNode?)x).ToArray()));

        var rb = WorldForgePackageCore.RollbackPackage(Pkg(), 2);
        Assert.True(rb["changed"]!.GetValue<bool>());
        Same(((JsonObject)N(RollbackJson)!["pkg"]!).ToJsonString(), rb["package"]!);
        Assert.False(WorldForgePackageCore.RollbackPackage(Pkg(), 10)["changed"]!.GetValue<bool>());
        var rb0 = WorldForgePackageCore.RollbackPackage(Pkg(), 0);
        Assert.True(rb0["changed"]!.GetValue<bool>());
        Assert.Empty(rb0["package"]!["decisionJournal"]!.AsArray());
        var ex = Assert.Throws<ArgumentException>(() => WorldForgePackageCore.RollbackPackage(Pkg(), -1));
        Assert.Equal("seq phải là số nguyên ≥ 0.", ex.Message);

        var diff = new JsonArray
        {
            WorldForgePackageCore.DiffEnrichment(null, null),
            WorldForgePackageCore.DiffEnrichment(N("""{"a":1,"b":{"c":2,"d":3}}"""), N("""{"a":1,"b":{"c":4,"e":5},"x":[1,2]}""")),
            WorldForgePackageCore.DiffEnrichment(N("[1,2]"), N("[1,3]"), 1),
            WorldForgePackageCore.DiffEnrichment(N("""{"a/b":{"c~d":1}}"""), N("""{"a/b":{"c~d":2}}""")),
        };
        for (var i = 0; i < DiffExpected.Length; i++) Same(DiffExpected[i], diff[i]!);
    }
}
