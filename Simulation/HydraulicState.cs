using System.Diagnostics;
using Universe.Generation;

namespace Universe.Simulation;

/// <summary>Planet-local conservative liquid state. The simulation thread owns cells and portal caches.</summary>
public sealed class HydraulicState(TerrainState terrain)
{
    public const double FixedStep = 1.0 / 30;
    private const double MinimumFlux = 1e-7;
    private const double Compression = .08;
    private readonly Dictionary<LiquidCellId, Cell> _cells = [];
    private readonly Dictionary<(LiquidCellId Low, int Axis), FaceAperture> _portals = [];
    private readonly Dictionary<LiquidReservoirId, ReservoirExchange> _exchange = [];
    private readonly HashSet<LiquidCellId> _awake = [];
    private readonly Dictionary<LiquidCellId, Transfer> _transfers = [];
    private double _remainder;
    private double _stepMilliseconds;

    public int Revision { get; private set; }
    public int CellCount => _cells.Count;
    public bool Active => _awake.Count != 0;

    private sealed class Cell(OpenVolume geometry)
    {
        public OpenVolume Geometry = geometry;
        public SurfaceLiquid Species;
        public double Volume;
        public double Displaced;
        public Double3 Flow;
        public double Surface => Geometry.Bottom + (Geometry.Top - Geometry.Bottom) *
            (Geometry.Capacity > 0 ? Math.Min(1, Volume / Geometry.Capacity) : 0);
        public double Head => Surface + Math.Max(0, Volume - Geometry.Capacity) / CompressibleStorage;
        public double CompressibleStorage => Math.Max(Geometry.Capacity * Compression, MinimumFlux);
        public double StorageSlope => Volume >= Geometry.Capacity
            ? CompressibleStorage : Geometry.Capacity / Math.Max(Geometry.Top - Geometry.Bottom, .125);

        public LiquidCellSample Sample(LiquidCellId id) =>
            new(id, Geometry.Capacity, Volume, Displaced, Geometry.Bottom, Geometry.Top, Surface, Head, Species, Flow);
    }

    private readonly record struct Transfer(double Outgoing, double Incoming, SurfaceLiquid Species, Double3 Flow);

    public bool TrySample(LiquidCellId id, out LiquidCellSample sample)
    {
        if (_cells.TryGetValue(id, out var cell))
        {
            sample = cell.Sample(id);
            return true;
        }
        sample = default;
        return false;
    }

    public HydraulicReport Inspect()
    {
        double liquid = 0, displaced = 0;
        foreach (var cell in _cells.Values)
        {
            liquid += cell.Volume;
            displaced += cell.Displaced;
        }
        double exchange = _exchange.Values.Sum(item => item.Net);
        long estimatedBytes = _cells.Count * 144L + _portals.Count * 152L + _awake.Count * 40L;
        return new(_cells.Count, _awake.Count, _portals.Count, liquid, displaced, exchange,
            liquid + displaced - exchange, _stepMilliseconds, estimatedBytes);
    }

    public HydraulicSave Save() => new(
        _cells.OrderBy(pair => pair.Key).Select(pair => new StoredLiquidCell(pair.Key, pair.Value.Volume,
            pair.Value.Displaced, pair.Value.Species, _awake.Contains(pair.Key))).ToArray(),
        _exchange.Values.OrderBy(exchange => exchange.Reservoir.Species).ThenBy(exchange => exchange.Reservoir.Landform)
            .ThenBy(exchange => exchange.Reservoir.Feature).ToArray(), _remainder);

    internal HydraulicSnapshot Capture()
    {
        if (_cells.Count == 0) return HydraulicSnapshot.Empty;
        var cells = _cells.OrderBy(pair => pair.Key).Select(pair =>
        {
            var sample = pair.Value.Sample(pair.Key);
            double datum = terrain.Planet.Radius;
            return sample with
            {
                Surface = datum + Math.Round((sample.Surface - datum) * 256) / 256,
                Volume = Math.Round(sample.Volume * 4096) / 4096
            };
        }).ToArray();
        return new(cells);
    }

    internal void Restore(HydraulicSave state)
    {
        _cells.Clear();
        _portals.Clear();
        _exchange.Clear();
        _awake.Clear();
        foreach (var entry in state.Cells)
        {
            var geometry = OpenVolume.Measure(terrain, entry.Id, import: false, out _);
            _cells.Add(entry.Id, new(geometry)
            {
                Volume = entry.Volume, Displaced = entry.Displaced, Species = entry.Species
            });
            if (entry.Awake) _awake.Add(entry.Id);
        }
        foreach (var exchange in state.Reservoirs) _exchange.Add(exchange.Reservoir, exchange);
        _remainder = state.ElapsedRemainder;
        Revision++;
    }

    internal (LiquidCellId Id, int FormerFaces)[] PrepareEdit(TerrainEdit edit)
    {
        // Scope the grid to the swept brush and two guard cells. Segment windows
        // avoid allocating the Cartesian bounding box of an elongated tunnel.
        const double guard = 2;
        double reach = edit.Radius + guard;
        var extent = new Double3(reach, reach, reach);
        var axis = (edit.End ?? edit.Center) - edit.Center;
        int segments = Math.Max(1, (int)Math.Ceiling(axis.Length / Math.Max(4, reach)));
        var affected = new HashSet<LiquidCellId>();
        for (int segment = 0; segment < segments; segment++)
        {
            var a = edit.Center + axis * (segment / (double)segments);
            var b = edit.Center + axis * ((segment + 1) / (double)segments);
            var lo = LiquidCellId.At(new Double3(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Min(a.Z, b.Z)) - extent);
            var hi = LiquidCellId.At(new Double3(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y), Math.Max(a.Z, b.Z)) + extent);
            for (long z = lo.Z; z <= hi.Z; z++)
            for (long y = lo.Y; y <= hi.Y; y++)
            for (long x = lo.X; x <= hi.X; x++)
            {
                var id = new LiquidCellId(x, y, z);
                if (edit.DistanceSquared(id.Center) < reach * reach) affected.Add(id);
            }
        }

        var prepared = new (LiquidCellId, int)[affected.Count];
        int index = 0;
        foreach (var id in affected.Order())
        {
            var cell = Acquire(id);
            int open = 0;
            if (edit.Operation == TerrainOperation.Deposit && cell.Volume > MinimumFlux)
                for (int face = 0; face < 6; face++)
                    if (Portal(id, face).Open) open |= 1 << face;
            prepared[index++] = (id, open);
        }
        return prepared;
    }

    internal void ApplyEdit((LiquidCellId Id, int FormerFaces)[] affected)
    {
        if (affected.Length == 0) return;
        var displaced = new List<(LiquidCellId Id, int FormerOpenFaces)>();
        foreach (var (id, formerlyOpen) in affected)
        {
            var cell = _cells[id];
            cell.Geometry = OpenVolume.Measure(terrain, id, import: false, out _);
            double excess = Math.Max(0, cell.Volume - cell.Geometry.Capacity);
            if (excess > 0)
            {
                displaced.Add((id, formerlyOpen));
                cell.Volume -= excess;
                cell.Displaced += excess;
            }
            for (int face = 0; face < 6; face++)
                _portals.Remove(PortalKey(id, face));
            Wake(id);
        }
        foreach (var (id, formerlyOpen) in displaced) MoveDisplaced(id, formerlyOpen);
        Revision++;
    }

    private bool MoveDisplaced(LiquidCellId id, int formerlyOpen)
    {
        var cell = _cells[id];
        bool moved = false;
        // Volume displaced by a wall can leave along a face it previously occupied.
        // If the entire neighborhood seals, keep the excess pending at its owner until it can vent.
        for (int face = 0; face < 6 && cell.Displaced > MinimumFlux; face++)
        {
            var neighbor = id.Neighbor(face);
            if (!_cells.TryGetValue(neighbor, out var other) || other.Geometry.Capacity == 0 ||
                other.Volume + other.Displaced > MinimumFlux && other.Species != cell.Species ||
                (formerlyOpen & (1 << face)) == 0 && !Portal(id, face).Open)
                continue;
            double amount = Math.Min(cell.Displaced,
                Math.Max(0, other.Geometry.Capacity + other.CompressibleStorage - other.Volume));
            if (amount <= 0) continue;
            other.Species = cell.Species;
            other.Volume += amount;
            cell.Displaced -= amount;
            Wake(neighbor);
            moved = true;
        }
        return moved;
    }

    public void Advance(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds < 0) throw new ArgumentOutOfRangeException(nameof(seconds));
        _remainder += seconds;
        while (_remainder >= FixedStep && _awake.Count > 0)
        {
            _remainder -= FixedStep;
            Step();
        }
        if (_awake.Count == 0) _remainder %= FixedStep;
    }

    private void Step()
    {
        long started = Stopwatch.GetTimestamp();
        int priorCellCount = _cells.Count;
        var processing = _awake.Order().ToArray();
        _awake.Clear();
        _transfers.Clear();
        bool moved = false;
        foreach (var id in processing)
        {
            var cell = _cells[id];
            cell.Flow = default;
            if (cell.Displaced > MinimumFlux)
            {
                double returned = Math.Min(cell.Displaced, Math.Max(0, cell.Geometry.Capacity - cell.Volume));
                cell.Displaced -= returned;
                cell.Volume += returned;
                moved |= returned > 0;
                moved |= MoveDisplaced(id, 0);
            }
        }

        foreach (var id in processing)
        {
            var cell = _cells[id];
            if (cell.Geometry.Capacity == 0) continue;
            for (int face = 0; face < 6; face++)
            {
                var neighbor = id.Neighbor(face);
                _cells.TryGetValue(neighbor, out var next);
                if (next is not null && (next.Geometry.Capacity == 0 ||
                    neighbor.CompareTo(id) < 0 && Array.BinarySearch(processing, neighbor) >= 0))
                    continue;

                var portal = Portal(id, face);
                if (!portal.Open) continue;
                LiquidReservoir? external = next is null
                    ? (face % 2 == 0 ? portal.LowReservoir : portal.HighReservoir) : null;
                if (next is null && external is null)
                {
                    if (cell.Volume <= MinimumFlux || portal.WettedArea(cell.Head) < .05) continue;
                    next = Acquire(neighbor);
                    if (next.Geometry.Capacity == 0) continue;
                }

                double otherHead = next?.Head ?? external!.Value.Liquid.Radius;
                double difference = cell.Head - otherHead;
                if (Math.Abs(difference) < .0001) continue;
                bool outward = difference > 0;
                var donor = outward ? cell : next;
                var receiver = outward ? next : cell;
                var donorId = outward ? id : neighbor;
                var receiverId = outward ? neighbor : id;
                var reservedDonor = _transfers.GetValueOrDefault(donorId);
                var reservedReceiver = _transfers.GetValueOrDefault(receiverId);
                var species = donor?.Species ?? external!.Value.Liquid.Species;
                if (species == SurfaceLiquid.None || receiver is not null &&
                    (receiver.Volume + receiver.Displaced > MinimumFlux && receiver.Species != species ||
                        reservedReceiver.Incoming > 0 && reservedReceiver.Species != species)) continue;
                double amount = Flux(id, portal, difference, Math.Max(cell.Head, otherHead), donor, receiver);
                if (donor is not null) amount = Math.Min(amount, donor.Volume - reservedDonor.Outgoing);
                if (receiver is not null) amount = Math.Min(amount,
                    receiver.Geometry.Capacity + receiver.CompressibleStorage - receiver.Volume - reservedReceiver.Incoming);
                if (amount <= MinimumFlux) continue;

                var flow = (receiverId.Center - donorId.Center) * (amount / FixedStep);
                if (donor is not null)
                    _transfers[donorId] = reservedDonor with { Outgoing = reservedDonor.Outgoing + amount, Flow = reservedDonor.Flow + flow };
                if (receiver is not null)
                    _transfers[receiverId] = reservedReceiver with
                    {
                        Incoming = reservedReceiver.Incoming + amount, Species = species, Flow = reservedReceiver.Flow + flow
                    };
                if (external is { } reservoir) Record(reservoir.Id, 0, outward ? -amount : amount);
            }
        }

        foreach (var (id, transfer) in _transfers)
        {
            var cell = _cells[id];
            cell.Volume = cell.Volume - transfer.Outgoing + transfer.Incoming;
            if (transfer.Incoming > 0) cell.Species = transfer.Species;
            cell.Flow = transfer.Flow;
            Wake(id);
        }
        if (moved || _transfers.Count > 0 || _cells.Count != priorCellCount) Revision++;
        _stepMilliseconds = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
    }

    private double Flux(LiquidCellId id, FaceAperture portal, double difference, double head, Cell? donor, Cell? receiver)
    {
        double gravity = terrain.Planet.GravityAt(id.Center).Length;
        double slope = Math.Min(donor?.StorageSlope ?? double.PositiveInfinity,
            receiver?.StorageSlope ?? double.PositiveInfinity);
        double discharge = .45 * portal.WettedArea(head) * Math.Sqrt(2 * gravity * Math.Abs(difference));
        return Math.Min(discharge * FixedStep, Math.Abs(difference) * slope / 6);
    }

    public (int Cells, bool ReservoirConnected) Connectivity(LiquidCellId start)
    {
        if (!_cells.TryGetValue(start, out var origin) || origin.Geometry.Capacity == 0)
            return default;
        var seen = new HashSet<LiquidCellId> { start };
        var pending = new Queue<LiquidCellId>();
        bool connected = false;
        pending.Enqueue(start);
        while (pending.TryDequeue(out var id))
        {
            for (int face = 0; face < 6; face++)
            {
                var portal = Portal(id, face);
                if (!portal.Open) continue;
                var neighbor = id.Neighbor(face);
                if (_cells.TryGetValue(neighbor, out var next))
                {
                    if (next.Geometry.Capacity > 0 && seen.Add(neighbor)) pending.Enqueue(neighbor);
                }
                else if ((face % 2 == 0 ? portal.LowReservoir : portal.HighReservoir) is not null)
                    connected = true;
            }
        }
        return (seen.Count, connected);
    }

    private Cell Acquire(LiquidCellId id)
    {
        if (_cells.TryGetValue(id, out var existing)) return existing;
        var geometry = OpenVolume.Measure(terrain, id, import: true, out var reservoirs);
        var cell = new Cell(geometry);
        _cells.Add(id, cell);
        if (reservoirs is not null)
        {
            cell.Species = reservoirs.OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key.Species).First().Key.Species;
            foreach (var (source, count) in reservoirs)
            {
                if (source.Species != cell.Species) continue;
                double amount = count / 64.0;
                cell.Volume += amount;
                Record(source, amount, 0);
            }
        }
        if (geometry.Capacity > 0) Wake(id);
        return cell;
    }

    private void Record(LiquidReservoirId source, double imported, double transferred)
    {
        _exchange.TryGetValue(source, out var old);
        _exchange[source] = new(source, old.Imported + imported, old.Transferred + transferred);
    }

    private void Wake(LiquidCellId id)
    {
        _awake.Add(id);
        for (int face = 0; face < 6; face++)
        {
            var neighbor = id.Neighbor(face);
            if (_cells.ContainsKey(neighbor)) _awake.Add(neighbor);
        }
    }

    private FaceAperture Portal(LiquidCellId id, int face)
    {
        var key = PortalKey(id, face);
        if (_portals.TryGetValue(key, out var portal)) return portal;
        portal = FaceAperture.Measure(terrain, key.Low, key.Axis);
        _portals.Add(key, portal);
        return portal;
    }

    private static (LiquidCellId Low, int Axis) PortalKey(LiquidCellId id, int face) =>
        (face % 2 == 0 ? id.Neighbor(face) : id, face / 2);
}
