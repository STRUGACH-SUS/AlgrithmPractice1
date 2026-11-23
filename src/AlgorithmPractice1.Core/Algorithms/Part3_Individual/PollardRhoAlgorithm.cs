using System.Numerics;
using AlgorithmPractice1.Core.Abstractions;
using AlgorithmPractice1.Core.Models;

namespace AlgorithmPractice1.Core.Algorithms.Part3_Individual;

/// <summary>
/// 10. Алгоритм Полларда «Ро» (факторизация составного числа N = p * q).
///
/// Реализация:
///  • поиск цикла по Бренту — вдвое меньше вычислений f(x), чем у классического
///    метода «черепахи и зайца» Флойда;
///  • пакетное вычисление НОД (раз в <see cref="BatchSize"/> шагов) — НОД
///    перестаёт быть самой дорогой операцией итерации;
///  • параметры траектории (c, x0) детерминированно выводятся из N, поэтому
///    замеры воспроизводимы от запуска к запуску;
///  • предусмотрены проверка простоты и защита от зацикливания.
///
/// Ожидаемое число шагов пропорционально sqrt(p) = O(N^{1/4}) = O(n).
///
/// Замечание об измерениях. «Ро» — рандомизированный алгоритм: число итераций
/// до нахождения делителя имеет большой относительный разброс (σ/μ ≈ 0.5).
/// Поэтому время одиночного запуска почти не отражает асимптотику и даёт
/// «рваную» кривую с большой MSE. Чтобы замер соответствовал ожидаемому
/// времени T(n) = C·n, внутри одного <see cref="ExecuteTyped"/> усредняется
/// <see cref="TrialsPerMeasurement"/> независимых запусков.
///
/// Замечание о прогреве. Первый вызов компилирует горячий путь JIT и подгружает
/// страницы памяти, из-за чего стартовые замеры могут быть вдвое медленнее
/// последующих. Поэтому разогрев выполняется в статическом конструкторе —
/// до того, как ExperimentRunner включит секундомер.
/// </summary>
public sealed class PollardRhoAlgorithm : AlgorithmBase<BigInteger, BigInteger>
{
    /// <summary>
    /// Количество независимых траекторий «ро», усредняемых в одном замере.
    /// 16 запусков уменьшают относительный разброс измеряемого времени
    /// примерно в sqrt(16) = 4 раза при приемлемой стоимости замера.
    /// </summary>
    private const int TrialsPerMeasurement = 16;

    /// <summary>Сколько раз повторить полный путь алгоритма при разогреве.</summary>
    private const int WarmupRuns = 8;

    /// <summary>Полупростое число-эталон для разогрева (~10^12).</summary>
    private const long WarmupSemiprime = 1_000_003L * 3_000_017L;

    /// <summary>Размер пачки шагов между вычислениями НОД.</summary>
    private const int BatchSize = 128;

    /// <summary>Предел попыток подобрать удачную траекторию для одного запуска.</summary>
    private const int MaxAttempts = 64;

    /// <summary>Малые простые для быстрой проверки тривиальных делителей.</summary>
    private static readonly int[] SmallPrimes =
    {
        3, 5, 7, 11, 13, 17, 19, 23, 29, 31, 37, 41, 43, 47, 53, 59, 61,
        67, 71, 73, 79, 83, 89, 97
    };

    /// <summary>
    /// Основания детерминированного теста Миллера–Рабина.
    /// Для N &lt; 3.3·10^24 набор даёт точный ответ, для больших N — вероятностный
    /// с ничтожно малой ошибкой.
    /// </summary>
    private static readonly int[] MillerRabinBases =
    {
        2, 3, 5, 7, 11, 13, 17, 19, 23, 29, 31, 37, 41, 43, 47, 53
    };

    public override string Id => "PollardRho";
    public override string DisplayName => "Алгоритм Полларда «Ро»";
    public override string Description => "Факторизация составного числа N = p·q методом Брента (улучшенный «ро» Полларда). Сложность O(N^{1/4}) = O(n).";
    public override AlgorithmCategory Category => AlgorithmCategory.Individual;
    public override MeasurementType MeasurementType => MeasurementType.Time;
    public override ComplexityFunctionType TheoreticalComplexity => ComplexityFunctionType.Linear;

    public override ExperimentConfig DefaultConfig => new()
    {
        NMax = 150,
        NStep = 25,
        RunsPerN = 3
    };

    public override BigInteger GenerateTypedInput(int n, ExperimentConfig config)
    {
        // Генерируем составное число N = p * q, где наименьший делитель p ~ n^2.
        // Тогда число итераций метода Полларда «Ро» ~ sqrt(p) ~ n, что дает чистое соответствие O(n).
        long targetP = 10000L + (long)n * n * 200;
        long p = NextPrime(targetP);
        long q = NextPrime(p * 3 + 10007);

        return new BigInteger(p) * new BigInteger(q);
    }

    public override BigInteger ExecuteTyped(BigInteger n, MeasurementContext? context)
    {
        if (n < 0) n = BigInteger.Abs(n);
        if (n <= 1) return n;
        if (n.IsEven) return 2;

        // Тривиальные делители ищутся мгновенно и не требуют итераций «ро».
        foreach (int prime in SmallPrimes)
        {
            if (n % prime == 0) return prime;
        }

        // Для простого числа делителя не существует: без этой проверки
        // алгоритм «ро» зациклился бы, перебирая параметры траектории.
        if (IsProbablePrime(n)) return n;

        ulong seed = Mix((ulong)(n & ulong.MaxValue));

        // Сам замер: усредняем время по нескольким независимым траекториям,
        // чтобы измерялась ожидаемая, а не случайная стоимость факторизации.
        BigInteger factor = n;
        for (int trial = 0; trial < TrialsPerMeasurement; trial++)
        {
            factor = FindFactor(n, seed, trial);
        }

        return factor;
    }

    /// <summary>
    /// Однократный разогрев типа: прогоняет горячий путь на эталонном
    /// полупростом числе, чтобы JIT скомпилировал методы до начала измерений.
    /// </summary>
    static PollardRhoAlgorithm()
    {
        BigInteger sample = WarmupSemiprime;
        ulong seed = Mix((ulong)WarmupSemiprime);

        for (int run = 0; run < WarmupRuns; run++)
        {
            for (int trial = 0; trial < TrialsPerMeasurement; trial++)
            {
                FindFactor(sample, seed, trial + run * TrialsPerMeasurement);
            }
        }
    }

    /// <summary>
    /// Один независимый запуск «ро»: подбирает удачную траекторию и возвращает
    /// нетривиальный делитель числа <paramref name="n"/>.
    /// </summary>
    private static BigInteger FindFactor(BigInteger n, ulong seed, int trial)
    {
        for (int attempt = 0; attempt < MaxAttempts; attempt++)
        {
            // Детерминированные псевдослучайные c ∈ [1, n-1] и x0 ∈ [2, n-2].
            ulong state = Mix(seed
                ^ ((ulong)(trial + 1) * 0x9E3779B97F4A7C15UL)
                ^ ((ulong)(attempt + 1) * 0xD1B54A32D192ED03UL));

            BigInteger c = 1 + NextBelow(ref state, n - 1);
            BigInteger x0 = 2 + NextBelow(ref state, n - 3);

            BigInteger divisor = BrentFactor(n, c, x0);
            if (divisor > 1 && divisor < n)
            {
                return divisor;
            }
            // divisor == n означает вырожденную траекторию (НОД «поймал» всё
            // число) — пробуем другие параметры.
        }

        // Недостижимо для составного n: вероятность 64 неудач подряд
        // астрономически мала. Возвращаем n как признак «делитель не найден».
        return n;
    }

    /// <summary>
    /// Поиск делителя методом Брента с пакетным вычислением НОД.
    /// Возвращает НОД, больший единицы (может быть равен n при неудаче).
    /// </summary>
    private static BigInteger BrentFactor(BigInteger n, BigInteger c, BigInteger x0)
    {
        BigInteger x = x0;
        BigInteger y = x0;
        BigInteger ys = x0;
        BigInteger product = 1;
        BigInteger g = 1;
        long r = 1;

        while (g == 1)
        {
            x = y;
            for (long i = 0; i < r; i++)
            {
                y = F(y, c, n);
            }

            long k = 0;
            while (k < r && g == 1)
            {
                ys = y;
                long limit = Math.Min(BatchSize, r - k);
                for (long i = 0; i < limit; i++)
                {
                    y = F(y, c, n);
                    product = product * BigInteger.Abs(x - y) % n;
                }

                g = BigInteger.GreatestCommonDivisor(product, n);
                k += BatchSize;
            }

            r <<= 1;
        }

        if (g == n)
        {
            // Пакетный НОД «перескочил» делитель: проходим последний отрезок
            // по одному шагу, начиная с сохранённой точки ys.
            do
            {
                ys = F(ys, c, n);
                g = BigInteger.GreatestCommonDivisor(BigInteger.Abs(x - ys), n);
            }
            while (g == 1);
        }

        return g;
    }

    private static BigInteger F(BigInteger value, BigInteger c, BigInteger n) =>
        (value * value + c) % n;

    /// <summary>Псевдослучайное значение из [0, bound).</summary>
    private static BigInteger NextBelow(ref ulong state, BigInteger bound)
    {
        state = Mix(state);
        return (BigInteger)state % bound;
    }

    /// <summary>Финализатор SplitMix64 — быстрый детерминированный ГПСЧ.</summary>
    private static ulong Mix(ulong z)
    {
        z += 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    /// <summary>Детерминированный тест Миллера–Рабина.</summary>
    private static bool IsProbablePrime(BigInteger n)
    {
        if (n < 2) return false;

        foreach (int prime in MillerRabinBases)
        {
            if (n == prime) return true;
            if (n % prime == 0) return false;
        }

        BigInteger d = n - 1;
        int s = 0;
        while (d.IsEven)
        {
            d >>= 1;
            s++;
        }

        foreach (int baseValue in MillerRabinBases)
        {
            BigInteger x = BigInteger.ModPow(baseValue, d, n);
            if (x == 1 || x == n - 1) continue;

            bool composite = true;
            for (int r = 1; r < s; r++)
            {
                x = BigInteger.ModPow(x, 2, n);
                if (x == n - 1)
                {
                    composite = false;
                    break;
                }
            }

            if (composite) return false;
        }

        return true;
    }

    private static long NextPrime(long start)
    {
        if (start <= 2) return 2;
        long candidate = start | 1;
        while (!IsPrime(candidate))
        {
            candidate += 2;
        }
        return candidate;
    }

    private static bool IsPrime(long num)
    {
        if (num <= 1) return false;
        if (num <= 3) return true;
        if (num % 2 == 0 || num % 3 == 0) return false;
        for (long i = 5; i * i <= num; i += 6)
        {
            if (num % i == 0 || num % (i + 2) == 0) return false;
        }
        return true;
    }
}
