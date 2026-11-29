using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace PresentationSimulator.Gesture
{
    /// <summary>3차원 벡터 (Unity 의존 없이 계산·검증하려고 double로 따로 둠).</summary>
    public struct V3
    {
        public double x, y, z;
        public V3(double x, double y, double z) { this.x = x; this.y = y; this.z = z; }
        public static V3 operator -(V3 a, V3 b) => new V3(a.x - b.x, a.y - b.y, a.z - b.z);
        public static V3 operator +(V3 a, V3 b) => new V3(a.x + b.x, a.y + b.y, a.z + b.z);
        public static V3 operator *(V3 a, double k) => new V3(a.x * k, a.y * k, a.z * k);
        public static V3 Cross(V3 a, V3 b) => new V3(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);
    }

    /// <summary>한 시점의 한 손 기록. 손이 안 잡혀도 머리 값은 있음.</summary>
    public sealed class HandSample
    {
        public double time;
        public bool tracked;
        public V3 headPos;
        public double hqx, hqy, hqz, hqw; // 머리 회전 (Unity 쿼터니언)
        public V3 palm;
        public V3[] tips; // 손목, 엄지끝, 검지끝, 중지끝, 약지끝, 소지끝 (TipNames 순서)
    }

    /// <summary>
    /// 손 기록을 GPT에 넘길 숫자 텍스트(chunk)로 바꿈.
    /// 해석은 안 하고 숫자만 정리: 0.2초 간격, 몸 기준 좌표, cm 정수, 변화 없으면 '=', 20초씩 자르고 앞뒤 3초 겹침.
    /// </summary>
    public static class HandTextBuilder
    {
        public const double ReferenceEyeHeightCm = 158;
        public const double ReferenceWindowSec = 0.5;
        public const double StepSec = 0.2;
        public const double BodyYawSmoothSec = 2.0;
        public const double ChangeCm = 2.0;
        public const double HeadChangeCm = 2.0;
        public const double HeadChangeDeg = 5.0;
        public const double ChunkSec = 20.0;
        public const double OverlapSec = 3.0;

        public static readonly string[] TipKeys = { "w", "th", "i", "m", "r", "p" };
        /// <summary>TipKeys 에 대응하는 관절 이름 (HandJointId 이름).</summary>
        public static readonly string[] TipNames = { "HandWristRoot", "HandThumbTip", "HandIndexTip", "HandMiddleTip", "HandRingTip", "HandPinkyTip" };

        public const string Legend =
@"# 손 모션 숫자 기록 (VR 헤드셋 핸드트래킹, 발표 연습 중인 한 사람)
# 시간 간격 0.2초. 단위 cm, 각도는 도(deg).
# 좌표계 = 몸 기준: 원점은 눈(머리) 위치. x=오른쪽+, y=위+, z=앞(몸이 향한 쪽)+
#   몸 방향은 머리 좌우 방향의 2초 평균이라, 고개만 잠깐 돌리면 손 좌표는 그대로임.
# 줄 형식:
#   t초 | H 높이 숙임 돌림 | L 손바닥(x,y,z) w th i m r p | R ...
#   H: 높이=눈높이(cm). 사람마다 키가 달라도 '서 있을 때 158cm'가 되도록 보정한 값이라,
#      서 있으면 158 안팎, 앉으면 약 115~125, 허리를 숙이면 그만큼 줄어듦.
#      숙임=+면 고개 숙임/-면 듦, 돌림=+면 오른쪽으로 고개 돌림
#   손바닥(x,y,z)는 눈 기준 위치. 그 뒤 w(손목), th(엄지끝), i(검지끝), m(중지끝), r(약지끝), p(소지끝)는
#   '손바닥 기준' 상대 위치(cm, 같은 몸 기준 축).
#   '=' 는 직전에 적힌 값에서 2cm 넘게 안 바뀜, '-' 는 트래킹 끊김.
#   't1~t2 | 변화 없음' 줄은 그 동안 머리·양손이 모두 거의 그대로였다는 뜻.
";

        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>녹화 시작 0.5초 동안 머리 높이 중앙값을 158cm로 맞추는 보정값(cm).</summary>
        public static double HeightOffsetCm(IReadOnlyList<HandSample> left, IReadOnlyList<HandSample> right)
        {
            var ys = left.Concat(right).Where(s => s.time <= ReferenceWindowSec).Select(s => s.headPos.y).OrderBy(y => y).ToList();
            if (ys.Count == 0) return 0;
            double median = ys.Count % 2 == 1 ? ys[ys.Count / 2] : (ys[ys.Count / 2 - 1] + ys[ys.Count / 2]) / 2;
            return ReferenceEyeHeightCm - median * 100;
        }

        /// <summary>chunk 번호(1부터)의 본 구간 시작 시각.</summary>
        public static double ChunkStart(int n) => (n - 1) * ChunkSec;

        /// <summary>전체 길이가 total 초일 때 chunk 개수 (python: np.arange(0, total, 20)).</summary>
        public static int ChunkCount(double total)
        {
            total = Math.Max(total, 1e-6);
            int n = 0;
            while (n * ChunkSec < total) n++;
            return n;
        }

        /// <summary>chunk n 을 만드는 데 필요한 데이터가 다 모였는지 (녹화 중 미리 만들 때).</summary>
        public static bool ChunkDataComplete(int n, double latestTime) => latestTime >= ChunkStart(n) + ChunkSec + OverlapSec;

        /// <summary>chunk 하나의 텍스트 (머리말 포함). total 은 지금까지의 전체 길이, isLast 면 마지막 구간 표시.</summary>
        public static string BuildChunk(IReadOnlyList<HandSample> left, IReadOnlyList<HandSample> right, int n, double total, bool isLast, double heightOffsetCm)
        {
            double s = ChunkStart(n);
            double a = Math.Max(0, s - OverlapSec), b = s + ChunkSec + OverlapSec;
            var subL = left.Where(x => x.time >= a && x.time < b).ToList();
            var subR = right.Where(x => x.time >= a && x.time < b).ToList();

            var sb = new StringBuilder(Legend);
            sb.Append($"# 구간 {n}{(isLast ? " (마지막 구간)" : "")}: {F1(a)}~{F1(Math.Min(b, total))}초 " +
                      $"(본 구간 {F1(s)}~{F1(Math.Min(s + ChunkSec, total))}초, 앞뒤 {OverlapSec:0}초 겹침)\n");
            foreach (string line in BuildLines(subL, subR, a, heightOffsetCm)) sb.Append(line).Append('\n');
            return sb.ToString();
        }

        /// <summary>python build_lines_offset + build_lines.</summary>
        private static List<string> BuildLines(List<HandSample> leftAbs, List<HandSample> rightAbs, double offset, double heightOffsetCm)
        {
            var result = new List<string>();
            if (leftAbs.Count == 0 || rightAbs.Count == 0) return result;

            double[] lt = leftAbs.Select(x => x.time - offset).ToArray();
            double[] rt = rightAbs.Select(x => x.time - offset).ToArray();
            double maxT = Math.Max(lt.Max(), rt.Max());

            var grid = new List<double>();
            for (int k = 0; k * StepSec <= maxT + 1e-6; k++) grid.Add(k * StepSec);
            int G = grid.Count;

            HandSample[] L = grid.Select(t => leftAbs[Nearest(lt, t)]).ToArray();
            HandSample[] R = grid.Select(t => rightAbs[Nearest(rt, t)]).ToArray();

            // 머리 (왼손 행에서 가져옴: python과 같게)
            var yaw = new double[G];
            var pitch = new double[G];
            for (int k = 0; k < G; k++)
            {
                V3 fwd = Rotate(L[k], new V3(0, 0, 1));
                yaw[k] = Math.Atan2(fwd.x, fwd.z);
                pitch[k] = -Deg(Math.Asin(Math.Max(-1, Math.Min(1, fwd.y))));
            }
            double[] bodyYaw = SmoothAngle(yaw, grid, BodyYawSmoothSec);

            var hands = new[] { ("L", L), ("R", R) };
            var lastHand = new Dictionary<string, object> { ["L"] = null, ["R"] = null };
            double[] lastHead = null;
            var rows = new List<(double t, string head, Dictionary<string, string> parts, bool changed)>();

            for (int k = 0; k < G; k++)
            {
                double eye = L[k].headPos.y * 100 + heightOffsetCm;
                double turn = Deg(WrapPi(yaw[k] - bodyYaw[k]));
                var headNow = new[] { eye, pitch[k], turn };
                bool headChanged = lastHead == null
                                   || Math.Abs(headNow[0] - lastHead[0]) > HeadChangeCm
                                   || Math.Abs(headNow[1] - lastHead[1]) > HeadChangeDeg
                                   || Math.Abs(headNow[2] - lastHead[2]) > HeadChangeDeg;
                string headText;
                if (headChanged)
                {
                    lastHead = headNow;
                    headText = $"H {F0(headNow[0], false)} {F0(headNow[1], true)} {F0(headNow[2], true)}";
                }
                else headText = "H =";

                var parts = new Dictionary<string, string>();
                bool anyHandChanged = false;
                foreach (var (side, H) in hands)
                {
                    HandSample h = H[k];
                    if (!h.tracked)
                    {
                        bool changed = !(lastHand[side] is string);
                        lastHand[side] = "untracked";
                        parts[side] = changed ? $"{side} -" : $"{side} =";
                        anyHandChanged |= changed;
                        continue;
                    }

                    V3 palm = ToBody(h.palm - L[k].headPos, bodyYaw[k]) * 100; // 머리는 왼손 행 기준 (python과 같게)
                    var rel = new V3[TipKeys.Length];
                    for (int j = 0; j < rel.Length; j++) rel[j] = ToBody(h.tips[j] - h.palm, bodyYaw[k]) * 100;

                    double[] vec = new double[3 + rel.Length * 3];
                    Put(vec, 0, palm);
                    for (int j = 0; j < rel.Length; j++) Put(vec, 3 + j * 3, rel[j]);

                    if (lastHand[side] is double[] prev && vec.Zip(prev, (x, y) => Math.Abs(x - y)).Max() <= ChangeCm)
                    {
                        parts[side] = $"{side} =";
                        continue;
                    }
                    lastHand[side] = vec;
                    anyHandChanged = true;
                    string tips = string.Join(" ", TipKeys.Select((key, j) => key + Vec(rel[j])));
                    parts[side] = $"{side} {Vec(palm)} {tips}";
                }
                rows.Add((grid[k], headText, parts, headChanged || anyHandChanged));
            }

            // 아무것도 안 바뀐 연속 줄을 하나로 합침
            int i = 0;
            while (i < rows.Count)
            {
                var r = rows[i];
                if (r.changed)
                {
                    result.Add($"{Shift(r.t, offset)} | {r.head} | {r.parts["L"]} | {r.parts["R"]}");
                    i++;
                    continue;
                }
                int j = i;
                while (j + 1 < rows.Count && !rows[j + 1].changed) j++;
                result.Add(j == i
                    ? $"{Shift(r.t, offset)} | 변화 없음"
                    : $"{Shift(r.t, offset)}~{Shift(rows[j].t, offset)} | 변화 없음");
                i = j + 1;
            }
            return result;
        }

        // ---------- 계산 도우미 ----------

        private static int Nearest(double[] times, double t)
        {
            int best = 0;
            double bestD = double.MaxValue;
            for (int i = 0; i < times.Length; i++)
            {
                double d = Math.Abs(times[i] - t);
                if (d < bestD) { bestD = d; best = i; }
            }
            return best;
        }

        /// <summary>Unity 쿼터니언으로 벡터 회전 (python quat_rotate).</summary>
        private static V3 Rotate(HandSample s, V3 v)
        {
            var u = new V3(s.hqx, s.hqy, s.hqz);
            V3 t = V3.Cross(u, v) * 2;
            return v + t * s.hqw + V3.Cross(u, t);
        }

        private static double[] SmoothAngle(double[] yaw, List<double> times, double window)
        {
            var outv = new double[yaw.Length];
            for (int i = 0; i < yaw.Length; i++)
            {
                double ss = 0, cc = 0;
                int n = 0;
                for (int j = 0; j < yaw.Length; j++)
                {
                    if (Math.Abs(times[j] - times[i]) <= window / 2)
                    {
                        ss += Math.Sin(yaw[j]);
                        cc += Math.Cos(yaw[j]);
                        n++;
                    }
                }
                outv[i] = Math.Atan2(ss / n, cc / n);
            }
            return outv;
        }

        private static V3 ToBody(V3 v, double bodyYaw)
        {
            double c = Math.Cos(-bodyYaw), s = Math.Sin(-bodyYaw);
            return new V3(c * v.x + s * v.z, v.y, -s * v.x + c * v.z);
        }

        /// <summary>numpy angle(exp(1j*x)) 와 같은 (-pi, pi] 감기.</summary>
        private static double WrapPi(double x) => Math.Atan2(Math.Sin(x), Math.Cos(x));

        private static double Deg(double r) => r * 180.0 / Math.PI;

        private static void Put(double[] arr, int i, V3 v) { arr[i] = v.x; arr[i + 1] = v.y; arr[i + 2] = v.z; }

        /// <summary>python fmt_vec: 짝수 반올림 정수, 0은 "0", 나머지는 부호 붙임.</summary>
        private static string Vec(V3 v) => "(" + string.Join(",", new[] { v.x, v.y, v.z }.Select(d =>
        {
            long n = (long)Math.Round(d, MidpointRounding.ToEven);
            return n == 0 ? "0" : (n > 0 ? "+" : "") + n.ToString(Inv);
        })) + ")";

        /// <summary>python f"{x:.0f}" / f"{x:+.0f}" (음수가 0으로 반올림되면 "-0").</summary>
        private static string F0(double d, bool plus)
        {
            bool neg = d < 0 || (d == 0 && double.IsNegative(d));
            string digits = Math.Round(Math.Abs(d), MidpointRounding.ToEven).ToString("0", Inv);
            return (neg ? "-" : plus ? "+" : "") + digits;
        }

        private static string F1(double d) => d.ToString("0.0", Inv);

        /// <summary>python: 상대 시각을 .1f로 적은 뒤 다시 읽어 offset을 더하고 .1f.</summary>
        private static string Shift(double t, double offset) =>
            F1(double.Parse(F1(t), Inv) + offset);
    }
}
