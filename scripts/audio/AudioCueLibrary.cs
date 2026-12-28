using System;
using System.Collections.Generic;
using Godot;

namespace Kuros.Audio
{
    /// <summary>
    /// 音频库：在 Inspector 中维护一组 Cue，运行时可按 Id 查询。
    /// </summary>
    [GlobalClass]
    public partial class AudioCueLibrary : Resource
    {
        [Export] public Godot.Collections.Array<AudioCue> Cues
        {
            get => _cues;
            set
            {
                _cues = value ?? new();
                _cache = null;
            }
        }

        private Godot.Collections.Array<AudioCue> _cues = new();
        private Dictionary<string, AudioCue?>? _cache;

        public AudioCue? GetCue(string cueId)
        {
            if (string.IsNullOrWhiteSpace(cueId))
            {
                return null;
            }

            if (_cache == null) Rebuild();
            return _cache!.GetValueOrDefault(cueId.Trim());
        }

        /// <summary>加载和运行时编辑后调用。歧义 ID 不参与播放，避免因数组顺序选错声音。</summary>
        public string[] Rebuild()
        {
            var errors = new List<string>();
            _cache = new Dictionary<string, AudioCue?>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < _cues.Count; i++)
            {
                var cue = _cues[i];
                if (cue == null || string.IsNullOrWhiteSpace(cue.CueId))
                {
                    errors.Add($"Cues[{i}] 缺少资源或 CueId");
                    continue;
                }
                string id = cue.CueId.Trim();
                if (!_cache.TryAdd(id, cue))
                {
                    errors.Add($"重复 CueId: {id}");
                    _cache[id] = null;
                }
                if (cue.Stream == null) errors.Add($"{id} 缺少音源");
                if (!string.IsNullOrWhiteSpace(cue.Bus) && AudioServer.GetBusIndex(cue.Bus) < 0)
                    errors.Add($"{id} 无效总线: {cue.Bus}");
            }
            return errors.ToArray();
        }
    }
}

