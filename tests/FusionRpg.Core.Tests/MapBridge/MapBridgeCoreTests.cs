using System.Text.Json.Nodes;
using FusionRpg.Contracts;
using FusionRpg.Core.MapBridge;
using Xunit;

namespace FusionRpg.Core.Tests.MapBridge;

public class MapBridgeCoreTests
{
    static readonly string[] PatchRaw = new[]
    {
        "{\"requestId\":\"req-1\",\"action\":\"apply_world_patch\",\"source\":\"world_sim\",\"payload\":{\"chatId\":\"chat-1\",\"ops\":[{\"op\":\"spawn_object\",\"contentRef\":\"obj:peasant\",\"position\":{\"x\":1,\"y\":2,\"z\":0},\"owner\":1,\"count\":2,\"storyId\":\"story-1\"}]}}",
        "{\"requestId\":\"req-1\",\"action\":\"apply_world_patch\",\"source\":\"world_sim\",\"payload\":{\"chatId\":\"chat-1\",\"ops\":[{\"op\":\"remove_object\",\"objectKey\":\"vcmi:1\"}]}}",
        "{\"requestId\":\"req-1\",\"action\":\"apply_world_patch\",\"source\":\"world_sim\",\"payload\":{\"chatId\":\"chat-1\",\"ops\":[{\"op\":\"move_object\",\"objectKey\":\"vcmi:1\",\"position\":{\"x\":1,\"y\":2,\"z\":0}}]}}",
        "{\"requestId\":\"req-1\",\"action\":\"apply_world_patch\",\"source\":\"world_sim\",\"payload\":{\"chatId\":\"chat-1\",\"ops\":[{\"op\":\"update_object\",\"objectKey\":\"vcmi:1\",\"owner\":2,\"army\":[{\"creatureRef\":\"creature:pikeman\",\"count\":3}]}]}}",
        "{\"requestId\":\"req-1\",\"action\":\"apply_world_patch\",\"source\":\"world_sim\",\"payload\":{\"chatId\":\"chat-1\",\"ops\":[{\"op\":\"set_hero_army\",\"objectKey\":\"vcmi:hero\",\"army\":[{\"creatureRef\":\"creature:archer\",\"count\":10}]}]}}",
        "{\"requestId\":\"req-1\",\"action\":\"apply_world_patch\",\"source\":\"world_sim\",\"payload\":{\"chatId\":\"chat-1\",\"ops\":[{\"op\":\"set_fog\",\"player\":1,\"tiles\":[{\"x\":1,\"y\":2,\"z\":0}],\"visibility\":\"visible\"}]}}",
        "{\"requestId\":\"req-1\",\"action\":\"apply_world_patch\",\"source\":\"world_sim\",\"payload\":{\"chatId\":\"chat-1\",\"ops\":[{\"op\":\"set_tile_terrain\",\"tiles\":[{\"x\":1,\"y\":2,\"z\":0}],\"terrain\":\"grass\"}]}}",
        "{\"requestId\":\"req-1\",\"action\":\"apply_world_patch\",\"source\":\"world_sim\",\"payload\":{\"chatId\":\"chat-1\",\"ops\":[{\"op\":\"set_tile_road\",\"tiles\":[{\"x\":1,\"y\":2,\"z\":0}],\"road\":\"dirt\",\"direction\":2}]}}",
        "{\"requestId\":\"req-1\",\"action\":\"apply_world_patch\",\"source\":\"world_sim\",\"payload\":{\"chatId\":\"chat-1\",\"ops\":[{\"op\":\"set_tile_river\",\"tiles\":[{\"x\":1,\"y\":2,\"z\":0}],\"river\":\"water\",\"direction\":1}]}}",
        "{\"requestId\":\"req-1\",\"action\":\"apply_world_patch\",\"source\":\"world_sim\",\"payload\":{\"chatId\":\"chat-1\",\"ops\":[{\"op\":\"set_tile_flags\",\"tiles\":[{\"x\":1,\"y\":2,\"z\":0}],\"terrainView\":5,\"terrainRotation\":2,\"riverRotation\":1,\"roadRotation\":0,\"coastal\":true,\"favorableWinds\":false}]}}",
        "{\"requestId\":\"req-1\",\"action\":\"apply_world_patch\",\"source\":\"world_sim\",\"payload\":{\"chatId\":\"chat-1\",\"ops\":[{\"op\":\"grant_resources\",\"player\":0,\"resources\":{\"gold\":100,\"wood\":2}}]}}",
        "{\"requestId\":\"req-1\",\"action\":\"apply_world_patch\",\"source\":\"world_sim\",\"payload\":{\"chatId\":\"chat-1\",\"ops\":[{\"op\":\"grant_units\",\"player\":0,\"army\":[{\"creature\":5,\"count\":10}]}]}}",
        "{\"requestId\":\"req-1\",\"action\":\"apply_world_patch\",\"source\":\"world_sim\",\"payload\":{\"chatId\":\"chat-1\",\"ops\":[{\"op\":\"spawn_hero\",\"player\":1,\"heroType\":2,\"position\":{\"x\":1,\"y\":2,\"z\":0},\"army\":[{\"creatureRef\":\"c\",\"count\":1}]}]}}",
        "{\"requestId\":\"req-1\",\"action\":\"apply_world_patch\",\"source\":\"world_sim\",\"payload\":{\"chatId\":\"chat-1\",\"ops\":[{\"op\":\"respawn_hero\",\"player\":1}]}}",
        "{\"requestId\":\"req-1\",\"action\":\"apply_world_patch\",\"source\":\"provision\",\"payload\":{\"chatId\":\"chat-1\",\"ops\":[{\"op\":\"grant_resources\",\"player\":0,\"resources\":{\"gold\":100}}]}}",
        "{\"requestId\":\"req-1\",\"action\":\"apply_world_patch\",\"source\":\"provision\",\"payload\":{\"chatId\":\"chat-1\",\"ops\":[{\"op\":\"grant_resources\",\"player\":0,\"resources\":{\"gold\":100}}]}}",
        "{\"requestId\":\"req-hash\",\"action\":\"apply_world_patch\",\"source\":\"world_sim\",\"payload\":{\"chatId\":\"chat-1\",\"ops\":[{\"op\":\"grant_resources\",\"player\":0,\"resources\":{\"gold\":100}}]},\"expectedRevision\":3,\"proposalId\":\"prop-1\"}",
        "null",
        "5",
        "[]",
        "{\"requestId\":\"req-1\",\"action\":\"apply_world_patch\",\"source\":\"world_sim\",\"payload\":{\"chatId\":\"chat-1\",\"ops\":[]}}",
        "{\"requestId\":\"req-1\",\"action\":\"apply_world_patch\",\"source\":\"world_sim\",\"payload\":{\"chatId\":\"chat-1\",\"ops\":[{\"op\":\"spawn_object\",\"contentRef\":\"x\",\"position\":{\"x\":1,\"y\":2,\"z\":0}}]},\"bogus\":1}",
        "{\"action\":\"apply_world_patch\",\"source\":\"world_sim\",\"payload\":{\"chatId\":\"c\",\"ops\":[{\"op\":\"remove_object\",\"objectKey\":\"k\"}]}}",
        "{\"requestId\":\"req-1\",\"action\":\"apply_world_patch\",\"source\":\"world_sim\",\"payload\":{\"chatId\":\"chat-1\",\"ops\":[{\"op\":\"remove_object\",\"objectKey\":\"k\"}]},\"proposalId\":\"\"}",
        "{\"requestId\":\"req-1\",\"action\":\"other\",\"source\":\"world_sim\",\"payload\":{\"chatId\":\"chat-1\",\"ops\":[{\"op\":\"remove_object\",\"objectKey\":\"k\"}]}}",
        "{\"requestId\":\"req-1\",\"action\":\"apply_world_patch\",\"source\":\"tool\",\"payload\":{\"chatId\":\"chat-1\",\"ops\":[{\"op\":\"remove_object\",\"objectKey\":\"k\"}]}}",
        "{\"requestId\":\"req-1\",\"action\":\"apply_world_patch\",\"source\":\"world_sim\",\"payload\":{\"chatId\":\"chat-1\",\"ops\":[{\"op\":\"remove_object\",\"objectKey\":\"k\"}]},\"expectedRevision\":-1}",
        "{\"requestId\":\"req-1\",\"action\":\"apply_world_patch\",\"source\":\"world_sim\",\"payload\":{\"chatId\":\"chat-1\",\"ops\":[{\"op\":\"remove_object\",\"objectKey\":\"k\"}]},\"expectedRevision\":1.5}",
        "{\"requestId\":\"req-1\",\"action\":\"apply_world_patch\",\"source\":\"world_sim\",\"payload\":\"bad\"}",
        "{\"requestId\":\"req-1\",\"action\":\"apply_world_patch\",\"source\":\"world_sim\",\"payload\":{\"chatId\":\"chat-1\",\"ops\":[{\"op\":\"remove_object\",\"objectKey\":\"k\"}],\"extra\":1}}",
        "{\"requestId\":\"r\",\"action\":\"apply_world_patch\",\"source\":\"world_sim\",\"payload\":{\"ops\":[{\"op\":\"remove_object\",\"objectKey\":\"k\"}]}}",
        "{\"requestId\":\"req-1\",\"action\":\"apply_world_patch\",\"source\":\"world_sim\",\"payload\":{\"chatId\":\"\",\"ops\":[{\"op\":\"remove_object\",\"objectKey\":\"k\"}]}}",
        "{\"requestId\":\"req-1\",\"action\":\"apply_world_patch\",\"source\":\"world_sim\",\"payload\":{\"chatId\":\"chat-1\",\"ops\":\"bad\"}}",
        "{\"requestId\":\"req-1\",\"action\":\"apply_world_patch\",\"source\":\"world_sim\",\"payload\":{\"chatId\":\"chat-1\",\"ops\":[{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"},{\"op\":\"remove_object\",\"objectKey\":\"k\"}]}}",
        "{\"requestId\":\"req-1\",\"action\":\"apply_world_patch\",\"source\":\"world_sim\",\"payload\":{\"chatId\":\"chat-1\",\"ops\":[5]}}",
        "{\"requestId\":\"req-1\",\"action\":\"apply_world_patch\",\"source\":\"world_sim\",\"payload\":{\"chatId\":\"chat-1\",\"ops\":[{\"op\":\"explode\"}]}}",
        "{\"requestId\":\"req-1\",\"action\":\"apply_world_patch\",\"source\":\"world_sim\",\"payload\":{\"chatId\":\"chat-1\",\"ops\":[{\"op\":\"remove_object\",\"objectKey\":\"k\",\"extra\":1}]}}",
        "{\"requestId\":\"req-1\",\"action\":\"apply_world_patch\",\"source\":\"world_sim\",\"payload\":{\"chatId\":\"chat-1\",\"ops\":[{\"op\":\"remove_object\"}]}}",
        "{\"requestId\":\"req-1\",\"action\":\"apply_world_patch\",\"source\":\"world_sim\",\"payload\":{\"chatId\":\"chat-1\",\"ops\":[{\"op\":\"spawn_object\",\"contentRef\":\"x\",\"position\":{\"x\":1,\"y\":2,\"z\":0},\"army\":[]}]}}",
        "{\"requestId\":\"req-1\",\"action\":\"apply_world_patch\",\"source\":\"world_sim\",\"payload\":{\"chatId\":\"chat-1\",\"ops\":[{\"op\":\"update_object\",\"objectKey\":\"k\",\"army\":\"bad\"}]}}",
        "{\"requestId\":\"req-1\",\"action\":\"apply_world_patch\",\"source\":\"world_sim\",\"payload\":{\"chatId\":\"chat-1\",\"ops\":[{\"op\":\"update_object\",\"objectKey\":\"k\",\"army\":[{\"creatureRef\":\"c\",\"count\":1,\"extra\":2}]}]}}",
        "{\"requestId\":\"req-1\",\"action\":\"apply_world_patch\",\"source\":\"world_sim\",\"payload\":{\"chatId\":\"chat-1\",\"ops\":[{\"op\":\"update_object\",\"objectKey\":\"k\",\"army\":[5]}]}}",
        "{\"requestId\":\"req-1\",\"action\":\"apply_world_patch\",\"source\":\"world_sim\",\"payload\":{\"chatId\":\"chat-1\",\"ops\":[{\"op\":\"grant_resources\",\"player\":0,\"resources\":{}}]}}",
        "{\"requestId\":\"req-1\",\"action\":\"apply_world_patch\",\"source\":\"world_sim\",\"payload\":{\"chatId\":\"chat-1\",\"ops\":[{\"op\":\"grant_resources\",\"player\":0,\"resources\":{\"gold\":1,\"tech\":2}}]}}",
        "{\"requestId\":\"req-1\",\"action\":\"apply_world_patch\",\"source\":\"world_sim\",\"payload\":{\"chatId\":\"chat-1\",\"ops\":[{\"op\":\"grant_resources\",\"player\":0,\"resources\":\"bad\"}]}}",
        "{\"requestId\":\"req-1\",\"action\":\"apply_world_patch\",\"source\":\"world_sim\",\"payload\":{\"chatId\":\"chat-1\",\"ops\":[{\"op\":\"grant_units\",\"player\":0,\"army\":[]}]}}",
        "{\"requestId\":\"req-1\",\"action\":\"apply_world_patch\",\"source\":\"world_sim\",\"payload\":{\"chatId\":\"chat-1\",\"ops\":[{\"op\":\"grant_units\",\"player\":0,\"army\":[{\"creature\":1,\"count\":1},{\"creature\":1,\"count\":1},{\"creature\":1,\"count\":1},{\"creature\":1,\"count\":1},{\"creature\":1,\"count\":1},{\"creature\":1,\"count\":1},{\"creature\":1,\"count\":1},{\"creature\":1,\"count\":1}]}]}}",
        "{\"requestId\":\"req-1\",\"action\":\"apply_world_patch\",\"source\":\"world_sim\",\"payload\":{\"chatId\":\"chat-1\",\"ops\":[{\"op\":\"grant_units\",\"player\":0,\"army\":[{\"creature\":-1,\"count\":1}]}]}}",
        "{\"requestId\":\"req-1\",\"action\":\"apply_world_patch\",\"source\":\"world_sim\",\"payload\":{\"chatId\":\"chat-1\",\"ops\":[{\"op\":\"grant_units\",\"player\":0,\"army\":[{\"creature\":1.5,\"count\":1}]}]}}",
        "{\"requestId\":\"req-1\",\"action\":\"apply_world_patch\",\"source\":\"world_sim\",\"payload\":{\"chatId\":\"chat-1\",\"ops\":[{\"op\":\"grant_units\",\"player\":0,\"army\":[{\"creature\":1,\"count\":0}]}]}}",
        "{\"requestId\":\"req-1\",\"action\":\"apply_world_patch\",\"source\":\"world_sim\",\"payload\":{\"chatId\":\"chat-1\",\"ops\":[{\"op\":\"grant_units\",\"player\":0,\"army\":[{\"creature\":1,\"count\":1000001}]}]}}",
        "{\"requestId\":\"req-1\",\"action\":\"apply_world_patch\",\"source\":\"world_sim\",\"payload\":{\"chatId\":\"chat-1\",\"ops\":[{\"op\":\"set_fog\",\"player\":0,\"tiles\":\"bad\",\"visibility\":\"visible\"}]}}",
        "{\"requestId\":\"req-1\",\"action\":\"apply_world_patch\",\"source\":\"world_sim\",\"payload\":{\"chatId\":\"chat-1\",\"ops\":[{\"op\":\"set_fog\",\"player\":0,\"tiles\":[{\"x\":1,\"y\":2,\"z\":0}],\"visibility\":\"light\"}]}}",
        "{\"requestId\":\"req-1\",\"action\":\"apply_world_patch\",\"source\":\"world_sim\",\"payload\":{\"chatId\":\"chat-1\",\"ops\":[{\"op\":\"set_tile_terrain\",\"tiles\":[],\"terrain\":\"grass\"}]}}",
        "{\"requestId\":\"req-1\",\"action\":\"apply_world_patch\",\"source\":\"world_sim\",\"payload\":{\"chatId\":\"chat-1\",\"ops\":[{\"op\":\"set_tile_terrain\",\"tiles\":[{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0},{\"x\":1,\"y\":2,\"z\":0}],\"terrain\":\"grass\"}]}}",
        "{\"requestId\":\"req-1\",\"action\":\"apply_world_patch\",\"source\":\"world_sim\",\"payload\":{\"chatId\":\"chat-1\",\"ops\":[{\"op\":\"set_tile_terrain\",\"tiles\":[{\"x\":1,\"y\":2}],\"terrain\":\"grass\"}]}}",
        "{\"requestId\":\"req-1\",\"action\":\"apply_world_patch\",\"source\":\"world_sim\",\"payload\":{\"chatId\":\"chat-1\",\"ops\":[{\"op\":\"set_tile_terrain\",\"tiles\":[{\"x\":1.5,\"y\":2,\"z\":0}],\"terrain\":\"grass\"}]}}",
        "{\"requestId\":\"req-1\",\"action\":\"apply_world_patch\",\"source\":\"world_sim\",\"payload\":{\"chatId\":\"chat-1\",\"ops\":[{\"op\":\"set_tile_terrain\",\"tiles\":[{\"x\":1,\"y\":2,\"z\":0}],\"terrain\":\"lava2\"}]}}",
        "{\"requestId\":\"req-1\",\"action\":\"apply_world_patch\",\"source\":\"world_sim\",\"payload\":{\"chatId\":\"chat-1\",\"ops\":[{\"op\":\"set_tile_road\",\"tiles\":[{\"x\":1,\"y\":2,\"z\":0}],\"road\":\"stone\",\"direction\":1}]}}",
        "{\"requestId\":\"req-1\",\"action\":\"apply_world_patch\",\"source\":\"world_sim\",\"payload\":{\"chatId\":\"chat-1\",\"ops\":[{\"op\":\"set_tile_river\",\"tiles\":[{\"x\":1,\"y\":2,\"z\":0}],\"river\":\"muddy\"}]}}",
        "{\"requestId\":\"req-1\",\"action\":\"apply_world_patch\",\"source\":\"world_sim\",\"payload\":{\"chatId\":\"chat-1\",\"ops\":[{\"op\":\"set_tile_flags\",\"tiles\":[{\"x\":1,\"y\":2,\"z\":0}]}]}}",
        "{\"requestId\":\"req-1\",\"action\":\"apply_world_patch\",\"source\":\"world_sim\",\"payload\":{\"chatId\":\"chat-1\",\"ops\":[{\"op\":\"set_tile_flags\",\"tiles\":[{\"x\":1,\"y\":2,\"z\":0}],\"terrainView\":256}]}}",
        "{\"requestId\":\"req-1\",\"action\":\"apply_world_patch\",\"source\":\"world_sim\",\"payload\":{\"chatId\":\"chat-1\",\"ops\":[{\"op\":\"set_tile_flags\",\"tiles\":[{\"x\":1,\"y\":2,\"z\":0}],\"terrainRotation\":4}]}}",
        "{\"requestId\":\"req-1\",\"action\":\"apply_world_patch\",\"source\":\"world_sim\",\"payload\":{\"chatId\":\"chat-1\",\"ops\":[{\"op\":\"set_tile_flags\",\"tiles\":[{\"x\":1,\"y\":2,\"z\":0}],\"riverRotation\":1.5}]}}",
        "{\"requestId\":\"req-1\",\"action\":\"apply_world_patch\",\"source\":\"world_sim\",\"payload\":{\"chatId\":\"chat-1\",\"ops\":[{\"op\":\"set_tile_flags\",\"tiles\":[{\"x\":1,\"y\":2,\"z\":0}],\"coastal\":1}]}}",
        "{\"requestId\":\"req-1\",\"action\":\"apply_world_patch\",\"source\":\"world_sim\",\"payload\":{\"chatId\":\"chat-1\",\"ops\":[{\"op\":\"set_tile_road\",\"tiles\":[{\"x\":1,\"y\":2,\"z\":0}],\"road\":\"dirt\",\"direction\":4}]}}",
        "{\"requestId\":\"req-1\",\"action\":\"apply_world_patch\",\"source\":\"world_sim\",\"payload\":{\"chatId\":\"chat-1\",\"ops\":[{\"op\":\"set_tile_road\",\"tiles\":[{\"x\":1,\"y\":2,\"z\":0}],\"road\":\"dirt\",\"direction\":1.5}]}}",
    };
    static readonly bool[] PatchAllowInternal = new[]
    {
        false,
        false,
        false,
        false,
        false,
        false,
        false,
        false,
        false,
        false,
        false,
        false,
        false,
        false,
        true,
        false,
        false,
        false,
        false,
        false,
        false,
        false,
        false,
        false,
        false,
        false,
        false,
        false,
        false,
        false,
        false,
        false,
        false,
        false,
        false,
        false,
        false,
        false,
        false,
        false,
        false,
        false,
        false,
        false,
        false,
        false,
        false,
        false,
        false,
        false,
        false,
        false,
        false,
        false,
        false,
        false,
        false,
        false,
        false,
        false,
        false,
        false,
        false,
        false,
        false,
        false,
        false,
    };
    static readonly string[] PatchExpected = new[]
    {
        "{\"ok\":true}",
        "{\"ok\":true}",
        "{\"ok\":true}",
        "{\"ok\":true}",
        "{\"ok\":true}",
        "{\"ok\":true}",
        "{\"ok\":true}",
        "{\"ok\":true}",
        "{\"ok\":true}",
        "{\"ok\":true}",
        "{\"ok\":true}",
        "{\"ok\":true}",
        "{\"ok\":true}",
        "{\"ok\":true}",
        "{\"ok\":true}",
        "{\"ok\":false,\"status\":\"refused\",\"refusal\":{\"code\":\"forbidden_source\",\"message\":\"World patch proposals require source \\\"world_sim\\\"\",\"details\":{\"source\":\"provision\"}},\"receipt\":null}",
        "{\"ok\":true}",
        "{\"ok\":false,\"status\":\"refused\",\"refusal\":{\"code\":\"invalid_request\",\"message\":\"world patch proposal must be an object\"},\"receipt\":null}",
        "{\"ok\":false,\"status\":\"refused\",\"refusal\":{\"code\":\"invalid_request\",\"message\":\"world patch proposal must be an object\"},\"receipt\":null}",
        "{\"ok\":false,\"status\":\"refused\",\"refusal\":{\"code\":\"invalid_request\",\"message\":\"world patch proposal must be an object\"},\"receipt\":null}",
        "{\"ok\":false,\"status\":\"refused\",\"refusal\":{\"code\":\"invalid_request\",\"message\":\"ops must be a non-empty array within 64 entries\"},\"receipt\":null}",
        "{\"ok\":false,\"status\":\"refused\",\"refusal\":{\"code\":\"invalid_field\",\"message\":\"Unsupported proposal field \\\"bogus\\\"\",\"details\":{\"field\":\"bogus\"}},\"receipt\":null}",
        "{\"ok\":false,\"status\":\"refused\",\"refusal\":{\"code\":\"invalid_request\",\"message\":\"requestId is required\"},\"receipt\":null}",
        "{\"ok\":false,\"status\":\"refused\",\"refusal\":{\"code\":\"invalid_field\",\"message\":\"proposalId must be a non-empty string\"},\"receipt\":null}",
        "{\"ok\":false,\"status\":\"refused\",\"refusal\":{\"code\":\"unsupported_operation\",\"message\":\"Only action \\\"apply_world_patch\\\" is supported\",\"details\":{\"action\":\"other\"}},\"receipt\":null}",
        "{\"ok\":false,\"status\":\"refused\",\"refusal\":{\"code\":\"forbidden_source\",\"message\":\"World patch proposals require source \\\"world_sim\\\"\",\"details\":{\"source\":\"tool\"}},\"receipt\":null}",
        "{\"ok\":false,\"status\":\"refused\",\"refusal\":{\"code\":\"invalid_field\",\"message\":\"expectedRevision must be a non-negative integer\",\"details\":{\"field\":\"expectedRevision\"}},\"receipt\":null}",
        "{\"ok\":false,\"status\":\"refused\",\"refusal\":{\"code\":\"invalid_field\",\"message\":\"expectedRevision must be a non-negative integer\",\"details\":{\"field\":\"expectedRevision\"}},\"receipt\":null}",
        "{\"ok\":false,\"status\":\"refused\",\"refusal\":{\"code\":\"invalid_field\",\"message\":\"payload must be an object\"},\"receipt\":null}",
        "{\"ok\":false,\"status\":\"refused\",\"refusal\":{\"code\":\"invalid_field\",\"message\":\"Unsupported proposal payload field \\\"extra\\\"\",\"details\":{\"field\":\"extra\"}},\"receipt\":null}",
        "{\"ok\":false,\"status\":\"refused\",\"refusal\":{\"code\":\"invalid_request\",\"message\":\"payload.chatId is required for world_sim proposals\"},\"receipt\":null}",
        "{\"ok\":false,\"status\":\"refused\",\"refusal\":{\"code\":\"invalid_request\",\"message\":\"payload.chatId is required for world_sim proposals\"},\"receipt\":null}",
        "{\"ok\":false,\"status\":\"refused\",\"refusal\":{\"code\":\"invalid_request\",\"message\":\"ops must be a non-empty array within 64 entries\"},\"receipt\":null}",
        "{\"ok\":false,\"status\":\"refused\",\"refusal\":{\"code\":\"invalid_request\",\"message\":\"ops must be a non-empty array within 64 entries\"},\"receipt\":null}",
        "{\"ok\":false,\"status\":\"refused\",\"refusal\":{\"code\":\"invalid_field\",\"message\":\"ops[0] must be an object with an op name\"},\"receipt\":null}",
        "{\"ok\":false,\"status\":\"refused\",\"refusal\":{\"code\":\"unsupported_operation\",\"message\":\"Unsupported operation \\\"explode\\\"\",\"details\":{\"op\":\"explode\"}},\"receipt\":null}",
        "{\"ok\":false,\"status\":\"refused\",\"refusal\":{\"code\":\"invalid_field\",\"message\":\"Unsupported field \\\"extra\\\" in operation \\\"remove_object\\\"\",\"details\":{\"field\":\"extra\",\"op\":\"remove_object\"}},\"receipt\":null}",
        "{\"ok\":false,\"status\":\"refused\",\"refusal\":{\"code\":\"invalid_field\",\"message\":\"Operation \\\"remove_object\\\" requires field \\\"objectKey\\\"\",\"details\":{\"field\":\"objectKey\",\"op\":\"remove_object\"}},\"receipt\":null}",
        "{\"ok\":false,\"status\":\"refused\",\"refusal\":{\"code\":\"invalid_field\",\"message\":\"Unsupported field \\\"army\\\" in operation \\\"spawn_object\\\"\",\"details\":{\"field\":\"army\",\"op\":\"spawn_object\"}},\"receipt\":null}",
        "{\"ok\":false,\"status\":\"refused\",\"refusal\":{\"code\":\"invalid_field\",\"message\":\"army must be an array\",\"details\":{\"op\":\"update_object\"}},\"receipt\":null}",
        "{\"ok\":false,\"status\":\"refused\",\"refusal\":{\"code\":\"invalid_field\",\"message\":\"Unsupported army entry field \\\"extra\\\"\",\"details\":{\"field\":\"extra\",\"op\":\"update_object\"}},\"receipt\":null}",
        "{\"ok\":false,\"status\":\"refused\",\"refusal\":{\"code\":\"invalid_field\",\"message\":\"army entry must be an object\",\"details\":{\"op\":\"update_object\"}},\"receipt\":null}",
        "{\"ok\":false,\"status\":\"refused\",\"refusal\":{\"code\":\"invalid_field\",\"message\":\"resources must be a non-empty object\",\"details\":{\"op\":\"grant_resources\"}},\"receipt\":null}",
        "{\"ok\":false,\"status\":\"refused\",\"refusal\":{\"code\":\"invalid_field\",\"message\":\"Unsupported resource \\\"tech\\\"\",\"details\":{\"field\":\"tech\",\"op\":\"grant_resources\"}},\"receipt\":null}",
        "{\"ok\":false,\"status\":\"refused\",\"refusal\":{\"code\":\"invalid_field\",\"message\":\"resources must be a non-empty object\",\"details\":{\"op\":\"grant_resources\"}},\"receipt\":null}",
        "{\"ok\":false,\"status\":\"refused\",\"refusal\":{\"code\":\"invalid_field\",\"message\":\"army must contain between 1 and 7 stacks\",\"details\":{\"op\":\"grant_units\"}},\"receipt\":null}",
        "{\"ok\":false,\"status\":\"refused\",\"refusal\":{\"code\":\"invalid_field\",\"message\":\"army must contain between 1 and 7 stacks\",\"details\":{\"op\":\"grant_units\"}},\"receipt\":null}",
        "{\"ok\":false,\"status\":\"refused\",\"refusal\":{\"code\":\"invalid_field\",\"message\":\"army creature must be a non-negative integer id\",\"details\":{\"op\":\"grant_units\"}},\"receipt\":null}",
        "{\"ok\":false,\"status\":\"refused\",\"refusal\":{\"code\":\"invalid_field\",\"message\":\"army creature must be a non-negative integer id\",\"details\":{\"op\":\"grant_units\"}},\"receipt\":null}",
        "{\"ok\":false,\"status\":\"refused\",\"refusal\":{\"code\":\"invalid_amount\",\"message\":\"army count must be an integer between 1 and 1000000\",\"details\":{\"op\":\"grant_units\"}},\"receipt\":null}",
        "{\"ok\":false,\"status\":\"refused\",\"refusal\":{\"code\":\"invalid_amount\",\"message\":\"army count must be an integer between 1 and 1000000\",\"details\":{\"op\":\"grant_units\"}},\"receipt\":null}",
        "{\"ok\":false,\"status\":\"refused\",\"refusal\":{\"code\":\"invalid_field\",\"message\":\"tiles must be an array\",\"details\":{\"op\":\"set_fog\"}},\"receipt\":null}",
        "{\"ok\":false,\"status\":\"refused\",\"refusal\":{\"code\":\"invalid_field\",\"message\":\"visibility must be visible or hidden\",\"details\":{\"op\":\"set_fog\"}},\"receipt\":null}",
        "{\"ok\":false,\"status\":\"refused\",\"refusal\":{\"code\":\"invalid_field\",\"message\":\"tiles must contain between 1 and 512 coordinates\",\"details\":{\"op\":\"set_tile_terrain\"}},\"receipt\":null}",
        "{\"ok\":false,\"status\":\"refused\",\"refusal\":{\"code\":\"invalid_field\",\"message\":\"tiles must contain between 1 and 512 coordinates\",\"details\":{\"op\":\"set_tile_terrain\"}},\"receipt\":null}",
        "{\"ok\":false,\"status\":\"refused\",\"refusal\":{\"code\":\"invalid_position\",\"message\":\"tile must be integer {x,y,z}\",\"details\":{\"op\":\"set_tile_terrain\"}},\"receipt\":null}",
        "{\"ok\":false,\"status\":\"refused\",\"refusal\":{\"code\":\"invalid_position\",\"message\":\"tile must be integer {x,y,z}\",\"details\":{\"op\":\"set_tile_terrain\"}},\"receipt\":null}",
        "{\"ok\":false,\"status\":\"refused\",\"refusal\":{\"code\":\"invalid_field\",\"message\":\"Unsupported terrain value\",\"details\":{\"op\":\"set_tile_terrain\"}},\"receipt\":null}",
        "{\"ok\":false,\"status\":\"refused\",\"refusal\":{\"code\":\"invalid_field\",\"message\":\"Unsupported road value\",\"details\":{\"op\":\"set_tile_road\"}},\"receipt\":null}",
        "{\"ok\":false,\"status\":\"refused\",\"refusal\":{\"code\":\"invalid_field\",\"message\":\"Unsupported river value\",\"details\":{\"op\":\"set_tile_river\"}},\"receipt\":null}",
        "{\"ok\":false,\"status\":\"refused\",\"refusal\":{\"code\":\"invalid_field\",\"message\":\"set_tile_flags requires at least one appearance field\",\"details\":{\"op\":\"set_tile_flags\"}},\"receipt\":null}",
        "{\"ok\":false,\"status\":\"refused\",\"refusal\":{\"code\":\"invalid_field\",\"message\":\"terrainView must be an integer between 0 and 255\",\"details\":{\"op\":\"set_tile_flags\"}},\"receipt\":null}",
        "{\"ok\":false,\"status\":\"refused\",\"refusal\":{\"code\":\"invalid_field\",\"message\":\"terrainRotation must be an integer between 0 and 3\",\"details\":{\"op\":\"set_tile_flags\"}},\"receipt\":null}",
        "{\"ok\":false,\"status\":\"refused\",\"refusal\":{\"code\":\"invalid_field\",\"message\":\"riverRotation must be an integer between 0 and 3\",\"details\":{\"op\":\"set_tile_flags\"}},\"receipt\":null}",
        "{\"ok\":false,\"status\":\"refused\",\"refusal\":{\"code\":\"invalid_field\",\"message\":\"coastal must be a boolean\",\"details\":{\"op\":\"set_tile_flags\"}},\"receipt\":null}",
        "{\"ok\":false,\"status\":\"refused\",\"refusal\":{\"code\":\"invalid_field\",\"message\":\"direction must be an integer between 0 and 3\",\"details\":{\"op\":\"set_tile_road\"}},\"receipt\":null}",
        "{\"ok\":false,\"status\":\"refused\",\"refusal\":{\"code\":\"invalid_field\",\"message\":\"direction must be an integer between 0 and 3\",\"details\":{\"op\":\"set_tile_road\"}},\"receipt\":null}",
    };
    static readonly string[] HashInput = new[]
    {
        "{\"action\":\"apply_world_patch\",\"source\":\"world_sim\",\"expectedRevision\":3,\"payload\":{\"chatId\":\"chat-1\",\"ops\":[{\"op\":\"set_tile_terrain\",\"tiles\":[{\"x\":1,\"y\":2,\"z\":0}],\"terrain\":\"grass\"}]}}",
        "{\"action\":\"apply_world_patch\",\"source\":\"world_sim\",\"expectedRevision\":null,\"payload\":{\"chatId\":\"chat-1\",\"ops\":[{\"op\":\"grant_resources\",\"player\":0,\"resources\":{\"wood\":2,\"gold\":1}}]}}",
    };
    static readonly string[] HashExpected = new[]
    {
        "\"sha256:14d421883bf62ea50653f0482cacd20292615b75cbf18385918a80ce0be607f1\"",
        "\"sha256:369ce0f38d046c71e6862e732164d290f80532ddd3c6fb3a237b3232987d66d7\"",
    };

    static JsonNode? N(string raw) => raw == "null" ? null : JsonNode.Parse(raw);
    static void Same(string expected, JsonNode actual) => Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expected), actual), $"{expected} != {actual.ToJsonString()}");

    [Fact]
    public void WorldPatchValidationAndIntentHashMatchBridgeBlueprintVectors()
    {
        Assert.Equal(PatchRaw.Length, PatchExpected.Length);
        for (var i = 0; i < PatchRaw.Length; i++)
        {
            var actual = WorldPatchCore.ValidateProposal(N(PatchRaw[i]), PatchAllowInternal[i]);
            Same(PatchExpected[i], actual);
        }
        for (var i = 0; i < HashInput.Length; i++)
            Assert.Equal(JsonNode.Parse(HashExpected[i])!.GetValue<string>(),
                WorldPatchCore.HashIntent(N(HashInput[i])));
    }

    [Fact]
    public void MapLifecycleDormancyEntryAndOutcomeMatchSpec()
    {
        Assert.Equal("dormant", MapLifecycleCore.Classify(FsmMapInstanceState.Defined, true, true));
        Assert.Equal("dormant", MapLifecycleCore.Classify(FsmMapInstanceState.Preparing, true, true));
        Assert.Equal("dormant", MapLifecycleCore.Classify(FsmMapInstanceState.RunningVcmi, false, true));
        Assert.Equal("dormant", MapLifecycleCore.Classify(FsmMapInstanceState.RunningVcmi, true, false));
        Assert.Equal("active", MapLifecycleCore.Classify(FsmMapInstanceState.RunningVcmi, true, true));
        Assert.Equal("dormant", MapLifecycleCore.Classify(FsmMapInstanceState.Suspended, true, true));
        Assert.Equal("terminal", MapLifecycleCore.Classify(FsmMapInstanceState.Completed, true, true));
        Assert.Equal("terminal", MapLifecycleCore.Classify(FsmMapInstanceState.Abandoned, true, true));
        Assert.True(MapLifecycleCore.TickingAllowed(FsmMapInstanceState.RunningVcmi, true, true));
        Assert.False(MapLifecycleCore.TickingAllowed(FsmMapInstanceState.RunningVcmi, true, false));
        Assert.False(MapLifecycleCore.TickingAllowed(FsmMapInstanceState.Suspended, true, true));
        Assert.True(MapLifecycleCore.IsValidOutcomeKind("cleared"));
        Assert.True(MapLifecycleCore.IsValidOutcomeKind("unchanged"));
        Assert.False(MapLifecycleCore.IsValidOutcomeKind("bogus"));

        Same("""{"ok":true,"action":"attach","from":"running_vcmi","to":"running_vcmi","regenerate":false,"dropSaveRef":false,"tickable":true,"steps":[]}""",
            MapLifecycleCore.EntryPlan(FsmMapInstanceState.RunningVcmi, true, true));
        Same("""{"ok":true,"action":"prepare","from":"defined","to":"preparing","regenerate":false,"dropSaveRef":false,"tickable":false,"steps":["prepare"]}""",
            MapLifecycleCore.EntryPlan(FsmMapInstanceState.Defined, false, false));
        Same("""{"ok":true,"action":"continue_prepare","from":"preparing","to":"preparing","regenerate":false,"dropSaveRef":false,"tickable":false,"steps":[]}""",
            MapLifecycleCore.EntryPlan(FsmMapInstanceState.Preparing, false, false));
        Same("""{"ok":true,"action":"regenerate","from":"suspended","to":"running_vcmi","regenerate":true,"dropSaveRef":true,"tickable":false,"steps":["regenerate","start"]}""",
            MapLifecycleCore.EntryPlan(FsmMapInstanceState.Suspended, false, false));
        Same("""{"ok":true,"action":"regenerate","from":"running_vcmi","to":"running_vcmi","regenerate":true,"dropSaveRef":true,"tickable":false,"steps":["suspend","regenerate","start"]}""",
            MapLifecycleCore.EntryPlan(FsmMapInstanceState.RunningVcmi, false, false));
        Same("""{"ok":false,"code":"map_terminal","message":"map in state completed cannot be entered"}""",
            MapLifecycleCore.EntryPlan(FsmMapInstanceState.Completed, false, false));
        Same("""{"ok":false,"code":"map_terminal","message":"map in state abandoned cannot be entered"}""",
            MapLifecycleCore.EntryPlan(FsmMapInstanceState.Abandoned, false, false));

        Same("""{"ok":true,"from":"defined","to":"preparing","regenerate":false,"tickable":false}""",
            MapLifecycleCore.ApplyOutcome(FsmMapInstanceState.Defined, "preparing", false, false));
        Same("""{"ok":true,"from":"preparing","to":"running_vcmi","regenerate":false,"tickable":false}""",
            MapLifecycleCore.ApplyOutcome(FsmMapInstanceState.Preparing, "started", false, false));
        Same("""{"ok":true,"from":"running_vcmi","to":"suspended","regenerate":false,"tickable":false}""",
            MapLifecycleCore.ApplyOutcome(FsmMapInstanceState.RunningVcmi, "suspended", true, true));
        Same("""{"ok":true,"from":"suspended","to":"running_vcmi","regenerate":true,"tickable":false}""",
            MapLifecycleCore.ApplyOutcome(FsmMapInstanceState.Suspended, "started", false, false));
        Same("""{"ok":true,"from":"running_vcmi","to":"completed","regenerate":false,"tickable":false}""",
            MapLifecycleCore.ApplyOutcome(FsmMapInstanceState.RunningVcmi, "completed", true, true));
        Same("""{"ok":false,"code":"invalid_transition","message":"Invalid mapInstance transition: completed → running_vcmi"}""",
            MapLifecycleCore.ApplyOutcome(FsmMapInstanceState.Completed, "started", true, true));
        Same("""{"ok":false,"code":"invalid_transition","message":"Invalid mapInstance transition: defined → completed"}""",
            MapLifecycleCore.ApplyOutcome(FsmMapInstanceState.Defined, "completed", false, false));
        Same("""{"ok":false,"code":"invalid_outcome","message":"map outcome must be preparing|started|running_vcmi|regenerate|suspended|completed|abandoned"}""",
            MapLifecycleCore.ApplyOutcome(FsmMapInstanceState.RunningVcmi, "bogus", true, true));
    }
}
