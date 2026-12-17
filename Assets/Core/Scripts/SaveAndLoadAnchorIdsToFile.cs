using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.XR.ARSubsystems;

public class SaveAndLoadAnchorIdsToFile
{
    private readonly string _filePath = Path.Combine(Application.persistentDataPath, "SavedAnchorIds.json");
    private bool _initialized;
    private readonly Awaitable _initializeTask;
    private readonly HashSet<SerializableGuid> _savedAnchorIds = new();

    public SaveAndLoadAnchorIdsToFile()
    {
        _initializeTask = PopulateSavedAnchorIdsFromFile();
    }

    public async Awaitable SaveAnchorIdAsync(SerializableGuid savedAnchorId)
    {
        try
        {
            if (!_initialized)
            {
                await _initializeTask;
            }

            _savedAnchorIds.Add(savedAnchorId);
            await WriteSavedAnchorIdsToFile();
        }
        catch (Exception e)
        {
            Debug.LogException(e);
        }
    }

    public async Awaitable RemoveAnchorIdAsync(SerializableGuid savedAnchorId)
    {
        try
        {
            if (!_initialized)
            {
                await _initializeTask;
            }

            _savedAnchorIds.Remove(savedAnchorId);
            await WriteSavedAnchorIdsToFile();
        }
        catch (Exception e)
        {
            Debug.LogException(e);
        }
    }

    public async Awaitable<HashSet<SerializableGuid>> LoadSavedAnchorIdsAsync()
    {
        if (!_initialized)
        {
            await _initializeTask;
        }

        return _savedAnchorIds;
    }

    private async Awaitable PopulateSavedAnchorIdsFromFile()
    {
        try
        {
            _savedAnchorIds.Clear();
            if (!File.Exists(_filePath))
            {
                return;
            }

            using var streamReader = File.OpenText(_filePath);
            using var jsonTextReader = new JsonTextReader(streamReader);

            var jArray = (JArray)await JToken.ReadFromAsync(jsonTextReader);
            foreach (var jobject in jArray)
            {
                var idAsJToken = jobject["guid"];
                if (idAsJToken == null)
                {
                    continue;
                }

                var idAsString = idAsJToken.Value<string>();
                var guid = new Guid(idAsString);
                var serializableGuid = new SerializableGuid(guid);
                _savedAnchorIds.Add(serializableGuid);
            }
        }
        catch (Exception e)
        {
            Debug.LogException(e);
        }
        finally
        {
            _initialized = true;
        }
    }

    private async Awaitable WriteSavedAnchorIdsToFile()
    {
        var jsonString = JsonConvert.SerializeObject(_savedAnchorIds, Formatting.Indented);
        await File.WriteAllTextAsync(_filePath, jsonString);
    }
}