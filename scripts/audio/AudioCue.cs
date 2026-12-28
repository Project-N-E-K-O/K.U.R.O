using Godot;

namespace Kuros.Audio
{
    /// <summary>
    /// 描述一段可复用的音频素材及其基础播放参数。
    /// </summary>
    [Tool, GlobalClass]
    public partial class AudioCue : Resource
    {
        [Export] public string CueId { get; set; } = string.Empty;
        [Export] public AudioStream? Stream { get; set; }
        /// <summary>短音在主音源及变体间轮换，连续两次避免抽到同一条。空项回退到主音源。</summary>
        [Export] public Godot.Collections.Array<AudioStream> Variants { get; set; } = new();
        [Export(PropertyHint.Range, "-80,6,0.1")] public float VolumeDb { get; set; } = 0f;
        [Export(PropertyHint.Range, "0.25,3,0.01")] public float PitchScale { get; set; } = 1f;
        [Export(PropertyHint.Range, "0,1,0.01")] public float PitchJitter { get; set; } = 0f;
        /// <summary>留空时短音使用 SFX，背景音乐使用 Music。</summary>
        [Export] public string Bus { get; set; } = "";
        [Export] public bool Loop { get; set; } = false;

        [ExportGroup("Playback limits")]
        /// <summary>越高越优先。只有更高优先级能打断正在播放的声音。</summary>
        [Export(PropertyHint.Range, "0,100,1")] public int Priority { get; set; } = 50;
        /// <summary>默认按 CueId 分组。材质变体等可显式共用一组。</summary>
        [Export] public string ConcurrencyGroup { get; set; } = "";
        [Export(PropertyHint.Range, "0,64,1")] public int MaxSimultaneous { get; set; }
        [Export(PropertyHint.Range, "0,5,0.01,or_greater")] public float MinIntervalSeconds { get; set; }

        [ExportGroup("World sounds")]
        /// <summary>用于暂停界面完成的操作确认，仍须通过世界、房间与听众检查。</summary>
        [Export] public bool PlayWhilePaused { get; set; }
        /// <summary>取消定位仍需通过房间检查，适合本房居中提示。</summary>
        [Export] public bool Spatial { get; set; } = true;
        [Export(PropertyHint.Range, "1,10000,1,or_greater")] public float MaxDistance { get; set; } = 2000;
        [Export(PropertyHint.Range, "0,8,0.05")] public float Attenuation { get; set; } = 1;
        [Export] public bool FollowSource { get; set; }
        /// <summary>跨房时还必须由事件来源明确指定当前听众。</summary>
        [Export] public bool AllowCrossRoom { get; set; }

        private int _lastVariation = -1;

        internal AudioStream SampleStream()
        {
            if (Loop || Variants == null || Variants.Count == 0) return Stream!;
            int count = Variants.Count + 1;
            bool skipLast = _lastVariation >= 0 && _lastVariation < count;
            int index = System.Random.Shared.Next(skipLast ? count - 1 : count);
            if (skipLast && index >= _lastVariation) index++;
            _lastVariation = index;
            return index == 0 ? Stream! : Variants[index - 1] ?? Stream!;
        }

        public float SamplePitchScale()
        {
            if (PitchJitter <= 0f)
            {
                return PitchScale;
            }

            // 音色变化不能消耗 Godot 的游戏随机序列。
            float jitter = (System.Random.Shared.NextSingle() * 2 - 1) * PitchJitter;
            return Mathf.Max(0.01f, PitchScale + jitter);
        }
    }
}

