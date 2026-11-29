namespace InterviewSim
{
    public enum InterviewType
    {
        OneOnOne,   // 면접관 1 : 지원자 1
        TwoOnOne,   // 면접관 2 : 지원자 1
        Group,      // 다대다
        Presentation // 발표 (청중 앞)
    }

    /// <summary>
    /// 회사 씬에서 고른 면접 유형을 면접실 씬으로 넘기는 저장소.
    /// 씬이 바뀌어도 값이 남도록 정적 필드로 둔다.
    /// </summary>
    public static class InterviewSelection
    {
        public static bool HasSelection { get; private set; }
        public static InterviewType Type { get; private set; }

        public static void Set(InterviewType type)
        {
            Type = type;
            HasSelection = true;
        }

        public static void Clear() => HasSelection = false;
    }
}
