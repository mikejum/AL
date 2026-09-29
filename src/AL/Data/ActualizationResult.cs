namespace AL.Data;

/// <summary>
/// ИТОГ АКТУАЛИЗАЦИИ.
///
/// <paramref name="PairMissing"/> — у актуализированного +плана задан контрагент-СВОЙ субъект,
/// а парного −плана у него не нашлось: создан только наш факт (окно предупредит).
///
/// <paramref name="OperationId"/> — записанная операция (0 — операций не записано).
/// </summary>
public sealed record ActualizationResult(bool PairMissing, int OperationId);
