using System.Numerics;
using System.Runtime.InteropServices;
using System.Diagnostics;
using Universe.Generation;
using Universe.Simulation;
using Veldrid;
using Veldrid.SPIRV;

namespace Universe.Rendering;

public readonly record struct PlanetCamera(Double3 Eye, Double3 Look, Double3 Up, bool Orbit, float MiningPulse,
    float HorizontalOffset = 0, bool Descending = false, bool TargetReticle = false);

public sealed class VulkanPlanetRenderer : IDisposable
{
    private const int InitialTileCapacity = 4096;
    private const int TileUploadsPerFrame = 8;
    private const int TileBuildBatchSize = 8;
    private const uint VertexStride = 52;
    private const int MaxCelestialDiscs = 96;
    private readonly GraphicsDevice _device;
    private TerrainState _terrain;
    private int _publishedTerrainRevision;
    private readonly CommandList _commands;
    private readonly DeviceBuffer _frameBuffer;
    private DeviceBuffer _offsetBuffer;
    private readonly ResourceLayout _frameLayout, _offsetLayout;
    private readonly ResourceSet _frameSet;
    private ResourceSet _offsetSet;
    private readonly DeviceBuffer _celestialBuffer;
    private readonly ResourceLayout _celestialLayout;
    private readonly ResourceSet _celestialSet;
    private readonly DiscCandidate[] _discCandidates = new DiscCandidate[MaxCelestialDiscs];
    private readonly SkyDisc[] _skyDiscs = new SkyDisc[MaxCelestialDiscs];
    private readonly Pipeline _terrainPipeline, _skyPipeline, _cloudPipeline;
    private readonly DeviceBuffer _cloudMesh, _cloudInstances;
    private readonly CloudStream _clouds = new();
    private readonly CloudInstance[] _cloudData = new CloudInstance[CloudStream.InstanceLimit];
    private readonly uint[] _cloudVertices = new uint[CloudMesh.LodCount];
    private readonly uint[] _cloudFirstVertex = new uint[CloudMesh.LodCount];
    private readonly uint[] _cloudDrawCounts = new uint[CloudMesh.LodCount];
    private readonly uint _stride;
    private byte[] _offsetData;
    private readonly Dictionary<TileKey,GpuMesh> _meshes = [];
    private TileKey[] _visible = [];
    private TileKey[] _wanted = [];
    private (TileKey Key, TerrainEdit[] Edits, TerrainEdit[] LiquidEdits)[] _wantedInputs = [];
    private Task<(TileKey Key, PlanetMesh Mesh)[]>? _building;
    private CancellationTokenSource? _buildCancellation;
    private (TileKey Key, PlanetMesh Mesh)[]? _ready;
    private int _uploaded;
    private Double3 _lastEye;
    private int _lastRevision = -1;
    private long _batchStarted;
    private bool _lastOrbit;
    private bool _lastDescent, _lastDescentNearSurface;
    private bool _continueRefinement;
    private Double3 _surfaceCenter;
    private bool _surfaceVisible;
    public bool Ready => !_terrain.Planet.Profile.Solid || _building is null && _ready is null && _visible.Length > 6;
    public bool CoversSurface(Double3 eye, double margin = 0) => _surfaceVisible &&
        (eye.Unit - _surfaceCenter.Unit).Length * _terrain.Planet.Radius < 16 - margin;
    public int TileCount => _visible.Length;
    public int EnvironmentalObjectCount
    {
        get
        {
            int count = 0;
            foreach (var key in _visible) count += _meshes[key].EnvironmentalObjectCount;
            return count;
        }
    }
    public void InvalidateEnvironmentalSurface()
    {
        CancelTileBuild();
        foreach (var tile in _meshes.Values) _device.DisposeWhenIdle(tile.Buffer);
        _meshes.Clear();
        _visible = [];
        _wanted = [];
        _wantedInputs = [];
        _ready = null;
        _lastRevision = -1;
        _publishedTerrainRevision = -1;
    }
    public int VolumeTileCount => _visible.Count(tile => tile.Volume);
    public int DeepestLevel { get; private set; }
    public Double3 InspectionDirection { get; private set; } = Double3.XAxis;
    public long VertexBufferBytes => _meshes.Values.Sum(mesh => (long)Math.Max(VertexStride, mesh.Count*VertexStride));
    public int DrawnTileCount { get; private set; }
    public int TriangleCount { get; private set; }
    public int CloudInstanceCount { get; private set; }
    public int CloudTriangleCount { get; private set; }
    public int JoinedCloudBankCount => CloudInstanceCount > 0 ? _clouds.MergedBankCount : 0;
    public double MeshBuildMilliseconds { get; private set; }
    public int PublishedTerrainRevision => _publishedTerrainRevision;
    public int TransitionCellCount { get; private set; }

    private sealed record GpuMesh(Double3 Origin, DeviceBuffer Buffer, uint Count, float Radius,
        int EnvironmentalObjectCount);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Frame(Matrix4x4 ViewProjection, Vector4 Right, Vector4 Up, Vector4 Forward,
        Vector4 EyeRadial, Vector4 Planetary, Vector4 Sun, Vector4 Hud, Vector4 Liquid, Vector4 Water,
        AtmosphereUniform Air, Vector4 Celestial);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct SkyDisc(Vector4 DirectionRadius, Vector4 LightKind, Vector4 ColorSeed, Vector4 Rotation);
    private readonly record struct DiscCandidate(double Distance, SkyDisc Disc) : IComparable<DiscCandidate>
    {
        public int CompareTo(DiscCandidate other) => other.Distance.CompareTo(Distance);
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct AtmosphereUniform(Vector4 Geometry, Vector4 Rayleigh, Vector4 Absorption,
        Vector4 AerosolScattering, Vector4 AerosolExtinction, Vector4 LowCloud, Vector4 HighCloud, Vector4 Weather)
    {
        public static AtmosphereUniform From(Planet planet)
        {
            var air = planet.Profile.Air;
            float occluder = (float)(1 - .65 * planet.Relief / planet.Radius);
            if (air.ReferencePressure == 0) return new() { Geometry = new(0,1,0,occluder) };

            // Compress miniature worlds vertically. The optical coefficients store full reference columns.
            float gasHeight = (float)Math.Clamp(air.ScaleHeight(planet.Gravity) / planet.Radius, .000004, .062);
            float aerosolHeight = gasHeight * (air.Aerosols.Species == Aerosol.None ? 1 : air.Aerosols.ScaleHeightRatio);
            var gas = air.VerticalGasOptics(planet.Gravity);
            var (extinction, albedo, asymmetry) = air.Aerosols.Species switch
            {
                Aerosol.MineralDust => (new Vector3(.93f,1,1.08f), new Vector3(.96f,.91f,.74f), .66f),
                Aerosol.OrganicHaze => (new Vector3(.72f,1.18f,1.58f), new Vector3(.99f,.69f,.34f), .56f),
                Aerosol.VolcanicAsh => (new Vector3(.89f,1,1.12f), new Vector3(.84f,.76f,.67f), .72f),
                Aerosol.TemperateAerosol => (new Vector3(.77f,1,1.28f),new Vector3(.98f,.97f,.95f),.62f),
                _ => (Vector3.Zero,Vector3.Zero,0f)
            };
            extinction *= air.Aerosols.OpticalDepth;
            var low = CloudStream.ClearMiniatureTerrain(planet,CloudStream.LayerGeometry(air.LowCloud,gasHeight));
            var high = CloudStream.ClearMiniatureTerrain(planet,CloudStream.LayerGeometry(air.HighCloud,gasHeight));
            // Allow a negligible residual along grazing paths before tapering at the boundary.
            float gasTop = gasHeight * Math.Clamp(MathF.Log(1 + (gas.Rayleigh + gas.Absorption).Length() /
                (MathF.Sqrt(gasHeight)*.00005f)),8,24);
            float aerosolTop = air.Aerosols.OpticalDepth > 0 ? aerosolHeight * Math.Clamp(MathF.Log(1 + extinction.Length() /
                (MathF.Sqrt(aerosolHeight)*.00005f)),8,24) : 0;
            float top = MathF.Max(1 + MathF.Max(gasTop,aerosolTop), MathF.Max(low.Y,high.Y) + gasHeight);
            ulong seed = air.WeatherSeed;
            float lowerDeck = planet.Profile.Solid ? 0 : air.LowCloud.Species == Condensate.AmmoniaIce ? 2 : 1;
            var weather = new Vector4((float)(seed & 1023) / 17, (float)((seed >> 10) & 1023) / 17,
                (float)((seed >> 20) & 1023) / 17,lowerDeck);
            return new(new(gasHeight,top,aerosolHeight,occluder),new(gas.Rayleigh,0),new(gas.Absorption,0),
                new(extinction * albedo,asymmetry),new(extinction,air.Aerosols.Species == Aerosol.MineralDust ? 1 : 0),
                low,high,weather);
        }
    }

    private AtmosphereUniform _atmosphere;
    public double SunElevation { get; init; } = 39;
    public bool CloudsEnabled { get; init; } = true;
    public bool AtmosphereEnabled { get; init; } = true;
    public CelestialView? SystemView { get; set; }

    public VulkanPlanetRenderer(GraphicsDevice device, TerrainState terrain)
    {
        if (device.BackendType != GraphicsBackend.Vulkan) throw new ArgumentException("Vulkan required.", nameof(device));
        _device = device;
        _terrain = terrain;
        var factory = device.ResourceFactory;
        _stride = Math.Max(16u, device.UniformBufferMinOffsetAlignment);
        _offsetData = new byte[_stride * InitialTileCapacity];
        _commands = factory.CreateCommandList();
        _frameBuffer = factory.CreateBuffer(new((uint)Marshal.SizeOf<Frame>(), BufferUsage.UniformBuffer));
        _offsetBuffer = factory.CreateBuffer(new((uint)_offsetData.Length, BufferUsage.UniformBuffer));
        _celestialBuffer = factory.CreateBuffer(new(16 + MaxCelestialDiscs * 64, BufferUsage.UniformBuffer));
        _frameLayout = factory.CreateResourceLayout(new ResourceLayoutDescription(
            new ResourceLayoutElementDescription("Frame", ResourceKind.UniformBuffer, ShaderStages.Vertex | ShaderStages.Fragment)));
        _offsetLayout = factory.CreateResourceLayout(new ResourceLayoutDescription(
            new ResourceLayoutElementDescription("Tile", ResourceKind.UniformBuffer, ShaderStages.Vertex,
                ResourceLayoutElementOptions.DynamicBinding)));
        _celestialLayout = factory.CreateResourceLayout(new ResourceLayoutDescription(
            new ResourceLayoutElementDescription("CelestialField", ResourceKind.UniformBuffer, ShaderStages.Fragment)));
        _frameSet = factory.CreateResourceSet(new(_frameLayout,_frameBuffer));
        _offsetSet = factory.CreateResourceSet(new(_offsetLayout, new DeviceBufferRange(_offsetBuffer, 0, 16)));
        _celestialSet = factory.CreateResourceSet(new(_celestialLayout, _celestialBuffer));
        var layout = new VertexLayoutDescription(
            new VertexElementDescription("position", VertexElementSemantic.TextureCoordinate, VertexElementFormat.Float3),
            new VertexElementDescription("normal", VertexElementSemantic.TextureCoordinate, VertexElementFormat.Float3),
            new VertexElementDescription("surface", VertexElementSemantic.TextureCoordinate, VertexElementFormat.Float4),
            new VertexElementDescription("liquidDepth", VertexElementSemantic.TextureCoordinate, VertexElementFormat.Float1),
            new VertexElementDescription("facetTint", VertexElementSemantic.TextureCoordinate, VertexElementFormat.Float1),
            new VertexElementDescription("shoreDistance", VertexElementSemantic.TextureCoordinate, VertexElementFormat.Float1));
        _terrainPipeline = Pipeline("Terrain", [layout], [_frameLayout,_offsetLayout], true);
        _skyPipeline = Pipeline("Sky", [], [_frameLayout,_celestialLayout], false);
        var cloudLayout = new VertexLayoutDescription(
            new VertexElementDescription("basePoint",VertexElementSemantic.TextureCoordinate,VertexElementFormat.Float3),
            new VertexElementDescription("baseNormal",VertexElementSemantic.TextureCoordinate,VertexElementFormat.Float3),
            new VertexElementDescription("alternatePoint",VertexElementSemantic.TextureCoordinate,VertexElementFormat.Float3),
            new VertexElementDescription("alternateNormal",VertexElementSemantic.TextureCoordinate,VertexElementFormat.Float3));
        var instances = new VertexLayoutDescription((uint)Marshal.SizeOf<CloudInstance>(),1,
            new VertexElementDescription("centerWidth",VertexElementSemantic.TextureCoordinate,VertexElementFormat.Float4),
            new VertexElementDescription("upHeight",VertexElementSemantic.TextureCoordinate,VertexElementFormat.Float4),
            new VertexElementDescription("eastDepth",VertexElementSemantic.TextureCoordinate,VertexElementFormat.Float4),
            new VertexElementDescription("colorPhase",VertexElementSemantic.TextureCoordinate,VertexElementFormat.Float4),
            new VertexElementDescription("visibility",VertexElementSemantic.TextureCoordinate,VertexElementFormat.Float4));
        _cloudPipeline = Pipeline("Cloud",[cloudLayout,instances],[_frameLayout],true,FaceCullMode.Back);
        var cloudVertices = new List<CloudMesh.Vertex>();
        for (int i = 0; i < _cloudVertices.Length; i++)
        {
            var mesh = CloudMesh.Build((CloudLod)i);
            _cloudFirstVertex[i] = (uint)cloudVertices.Count;
            _cloudVertices[i] = (uint)mesh.Length;
            cloudVertices.AddRange(mesh);
        }
        uint cloudVertexSize = (uint)Marshal.SizeOf<CloudMesh.Vertex>();
        _cloudMesh = factory.CreateBuffer(new((uint)cloudVertices.Count*cloudVertexSize,BufferUsage.VertexBuffer));
        _device.UpdateBuffer<CloudMesh.Vertex>(_cloudMesh,0,CollectionsMarshal.AsSpan(cloudVertices));
        _cloudInstances = factory.CreateBuffer(new((uint)(_cloudData.Length*Marshal.SizeOf<CloudInstance>()),BufferUsage.VertexBuffer | BufferUsage.Dynamic));

        SetTerrain(terrain);
    }

    public void SetTerrain(TerrainState terrain)
    {
        CancelTileBuild();
        _terrain = terrain;
        _publishedTerrainRevision = 0;
        _atmosphere = AtmosphereUniform.From(terrain.Planet);
        _clouds.Reset();
        foreach (var mesh in _meshes.Values) _device.DisposeWhenIdle(mesh.Buffer);
        _meshes.Clear();
        _ready = null;
        _wanted = [];
        _wantedInputs = [];
        _lastRevision = -1;
        _continueRefinement = false;
        _surfaceVisible = false;
        DeepestLevel = 0;
        DrawnTileCount = 0;
        TriangleCount = 0;
        TransitionCellCount = 0;
        MeshBuildMilliseconds = 0;
        _visible = terrain.Planet.Profile.Solid ? Enumerable.Range(0,6).Select(face => new TileKey(new(face,0,0,0), false, 0)).ToArray() : [];
        foreach (var tile in _visible) Upload(tile, PlanetMesh.Build(terrain.Planet,tile,[]));
    }

    private Pipeline Pipeline(string name, VertexLayoutDescription[] vertices, ResourceLayout[] layouts, bool depth,
        FaceCullMode culling = FaceCullMode.None)
    {
        string root = AppContext.BaseDirectory;
        string shared = File.ReadAllText(Path.Combine(root,"Common.glsl"));
        string atmosphere = File.ReadAllText(Path.Combine(root,"Atmosphere.glsl"));
        byte[] Source(string stage) => System.Text.Encoding.UTF8.GetBytes(
            File.ReadAllText(Path.Combine(root,$"{name}.{stage}.glsl")).Replace("//FRAME",shared).Replace("//ATMOSPHERE",atmosphere));
        var shaders = _device.ResourceFactory.CreateFromSpirv(
            new ShaderDescription(ShaderStages.Vertex,Source("vert"),"main"),
            new ShaderDescription(ShaderStages.Fragment,Source("frag"),"main"));
        try
        {
            return _device.ResourceFactory.CreateGraphicsPipeline(new GraphicsPipelineDescription(
                BlendStateDescription.SingleOverrideBlend,
                new DepthStencilStateDescription(true,depth,ComparisonKind.GreaterEqual),
                new RasterizerStateDescription(culling,PolygonFillMode.Solid,FrontFace.CounterClockwise,true,false),
                PrimitiveTopology.TriangleList, new ShaderSetDescription(vertices,shaders), layouts,
                _device.MainSwapchain.Framebuffer.OutputDescription));
        }
        finally
        {
            foreach (var shader in shaders) shader.Dispose();
        }
    }

    public void Update(PlanetCamera camera)
    {
        if (!_terrain.Planet.Profile.Solid) return;
        if (_building is { IsCompleted: true })
        {
            try
            {
                _ready = _building.GetAwaiter().GetResult();
                MeshBuildMilliseconds = Stopwatch.GetElapsedTime(_batchStarted).TotalMilliseconds;
            }
            catch (OperationCanceledException)
            {
                _ready = null;
            }
            _building = null;
            _buildCancellation?.Dispose();
            _buildCancellation = null;
            _uploaded = 0;
        }
        if (_ready is not null)
        {
            int end = Math.Min(_ready.Length, _uploaded + TileUploadsPerFrame);
            for (; _uploaded < end; _uploaded++)
            {
                Upload(_ready[_uploaded].Key,_ready[_uploaded].Mesh);
                _ready[_uploaded] = default;
            }
            if (_uploaded != _ready.Length) return;

            _ready = null;
            if (_wanted.Any(key => !_meshes.ContainsKey(key)))
            {
                // Finish the current snapshot before selecting again. Replacing it on
                // every batch while descending can prevent any set from publishing.
                StartTileBatch();
                return;
            }

            _visible = _wanted;
            _publishedTerrainRevision = _lastRevision;
            TransitionCellCount = _visible.Sum(tile => CountTransitions(tile.EdgeStitches));
            DeepestLevel = _visible.Max(tile => tile.Patch.Level);
            _surfaceVisible = _visible.Any(tile => tile.Volume);
            _surfaceCenter = _lastEye;
            _ready = null;
            var active = _visible.ToHashSet();
            foreach (var key in _meshes.Keys.Where(key => !active.Contains(key)).ToArray())
            {
                _device.DisposeWhenIdle(_meshes[key].Buffer);
                _meshes.Remove(key);
            }
            // Publish a complete stitched intermediate set before refining again.
            // This also advances refinement when the camera is stationary.
            if (_continueRefinement) _lastRevision = -1;
        }
        if (_building is not null) return;
        double altitude = Math.Max(0,PatchStream.Clearance(_terrain.Planet,camera.Eye));
        bool nearSurface = camera.Descending && altitude < PatchStream.SurfaceDetailAltitude;
        double travelThreshold = Math.Max(16,Math.Min(_terrain.Planet.Radius * .075,Math.Max(16,altitude * .15)));
        if (_lastRevision == _terrain.Revision && _lastOrbit == camera.Orbit && _lastDescent == camera.Descending &&
            _lastDescentNearSurface == nearSurface && (camera.Eye-_lastEye).Length < travelThreshold) return;

        _lastEye = camera.Eye;
        _lastRevision = _terrain.Revision;
        _lastOrbit = camera.Orbit;
        _lastDescent = camera.Descending;
        _lastDescentNearSurface = nearSurface;
        int nextLevel = _visible.Length == 0 ? 1 : _visible.Max(tile => tile.Patch.Level) + 1;
        var selected = PatchStream.Select(_terrain,camera,nextLevel);
        _continueRefinement = selected.Any(tile => tile.Key.Patch.Level == nextLevel);
        var inputs = selected.Where(tile =>
            PatchStream.KeepResident(_terrain.Planet, camera.Eye, tile.Key, tile.Edits)).ToArray();
        _wantedInputs = inputs;
        _wanted = inputs.Select(tile => tile.Key).ToArray();
        StartTileBatch();
    }

    private void StartTileBatch()
    {
        var missing = _wantedInputs.Where(tile => !_meshes.ContainsKey(tile.Key)).Take(TileBuildBatchSize).ToArray();
        if (missing.Length == 0)
        {
            _uploaded = 0;
            _ready = [];
            return;
        }
        var planet = _terrain.Planet;
        _buildCancellation = new CancellationTokenSource();
        var cancellation = _buildCancellation.Token;
        _batchStarted = Stopwatch.GetTimestamp();
        _building = Task.Run(() =>
        {
            var results = new (TileKey,PlanetMesh)[missing.Length];
            Parallel.For(0, missing.Length, new ParallelOptions
                {
                    CancellationToken = cancellation,
                    MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount-1,1,4)
                },
                i => results[i] = (missing[i].Key,PlanetMesh.Build(planet,missing[i].Key,missing[i].Edits,missing[i].LiquidEdits)));
            return results;
        }, cancellation);
    }

    private void CancelTileBuild()
    {
        if (_building is null || _buildCancellation is not { } cancellation) return;
        cancellation.Cancel();
        _ = _building.ContinueWith(task =>
        {
            _ = task.Exception;
            cancellation.Dispose();
        }, TaskScheduler.Default);
        _building = null;
        _buildCancellation = null;
    }

    private void Upload(TileKey key, PlanetMesh mesh)
    {
        uint count = (uint)mesh.Vertices.Length;
        var buffer = _device.ResourceFactory.CreateBuffer(new(Math.Max(VertexStride,count*VertexStride),BufferUsage.VertexBuffer));
        if (count > 0) _device.UpdateBuffer(buffer,0,mesh.Vertices);
        float radius = MathF.Sqrt(mesh.Vertices.Length == 0 ? 0 : mesh.Vertices.Max(vertex => vertex.Position.LengthSquared()));
        _meshes.Add(key,new(mesh.Origin,buffer,count,radius,mesh.EnvironmentalObjectCount));
    }

    private static int CountTransitions(PatchEdgeStitches edges) =>
        BitOperations.PopCount(edges.Left) + BitOperations.PopCount(edges.Right) +
        BitOperations.PopCount(edges.Bottom) + BitOperations.PopCount(edges.Top);

    private void EnsureOffsetCapacity(int count)
    {
        int requested = checked(count * (int)_stride);
        if (requested <= _offsetData.Length) return;
        int capacity = Math.Max(requested, checked(_offsetData.Length * 2));
        var factory = _device.ResourceFactory;
        var buffer = factory.CreateBuffer(new((uint)capacity, BufferUsage.UniformBuffer));
        var set = factory.CreateResourceSet(new(_offsetLayout, new DeviceBufferRange(buffer, 0, 16)));
        _device.DisposeWhenIdle(_offsetSet);
        _device.DisposeWhenIdle(_offsetBuffer);
        _offsetSet = set;
        _offsetBuffer = buffer;
        _offsetData = new byte[capacity];
    }

    public void Draw(PlanetCamera camera, float animationSeconds, Action<CommandList>? overlay = null, bool overlayOnly = false)
    {
        InspectionDirection = camera.Eye.Unit;
        Record(_device.MainSwapchain.Framebuffer,camera,animationSeconds,overlay,overlayOnly: overlayOnly);
        _device.SubmitCommands(_commands);
        _device.SwapBuffers();
    }

    private void Record(Framebuffer target, PlanetCamera camera, float animationSeconds, Action<CommandList>? overlay,
        Texture? color = null, Texture? staging = null, bool overlayOnly = false)
    {
        if (overlayOnly)
        {
            DrawnTileCount = TriangleCount = CloudInstanceCount = CloudTriangleCount = 0;
            _commands.Begin();
            _commands.SetFramebuffer(target);
            _commands.SetFullViewports();
            _commands.SetFullScissorRects();
            _commands.ClearColorTarget(0, new RgbaFloat(.024f,.036f,.054f,1));
            _commands.ClearDepthStencil(0);
            FinishFrame(overlay, color, staging);
            return;
        }

        var planet = _terrain.Planet;
        var forward = camera.Look.Unit;
        var right = Double3.Cross(forward,camera.Up).Unit;
        var up = Double3.Cross(right,forward).Unit;
        var view = Matrix4x4.CreateLookAt(Vector3.Zero,forward.Float,up.Float);
        float aspect = (float)target.Width / target.Height;
        const float tangent = .66f;
        var reversedZ = new Matrix4x4(1/(aspect*tangent),0,0,0, 0,-1/tangent,0,0,
            -camera.HorizontalOffset,0,0,-1, 0,0,.065f,0);
        var activeSystem = SystemView ?? throw new InvalidOperationException(
            "The simulation must provide the celestial view used for both sunlight and sky rendering.");
        float detail = activeSystem.TerrainWeight;
        CelestialObject star = default;
        bool hasStar = false;
        foreach (var celestial in activeSystem.Objects.Span)
        {
            if (!celestial.Luminous) continue;
            star = celestial;
            hasStar = true;
            break;
        }
        if (!hasStar) throw new InvalidOperationException("The simulated celestial view has no luminous star.");
        var sun = (star.Center - camera.Eye).Unit;
        var air = detail == 0 ? default : _atmosphere with
        {
            Rayleigh = _atmosphere.Rayleigh * detail, Absorption = _atmosphere.Absorption * detail,
            AerosolScattering = _atmosphere.AerosolScattering * detail, AerosolExtinction = _atmosphere.AerosolExtinction * detail
        };
        float approachAltitude = camera.Descending ? (float)Math.Max(0,PatchStream.Clearance(planet,camera.Eye)) : 0;
        var localLiquid = _terrain.LiquidAt(camera.Eye);
        var waterOptics = localLiquid?.Species switch
        {
            SurfaceLiquid.Water => new Vector4(.12f,.035f,.015f,.62f),
            SurfaceLiquid.Methane => new Vector4(.065f,.052f,.036f,.48f),
            _ => Vector4.Zero
        };
        var frame = new Frame(view * reversedZ, new(right.Float * (aspect*tangent),camera.HorizontalOffset),
            new(up.Float*tangent,0),new(forward.Float,approachAltitude),
            new(camera.Eye.Unit.Float,(float)(camera.Eye.Length/planet.Radius)),
            new((float)(1/planet.Radius),0,planet.Profile.SeaLevel != null && planet.Profile.Liquid.X > .9f ? 1 : 0,animationSeconds),
            new(sun.Float,0),new(target.Width*.5f*(1+camera.HorizontalOffset),target.Height*.5f,
                camera.TargetReticle || !camera.Orbit && !camera.Descending ? 1 : 0,
                camera.TargetReticle ? 1 : camera.MiningPulse),
            new(localLiquid?.Species == SurfaceLiquid.Methane ? new Vector3(.19f,.27f,.34f) :
                localLiquid?.Landform != LiquidLandform.Sea ? new Vector3(.05f,.39f,.59f) : planet.Profile.Liquid,
                (float)((localLiquid?.Radius ?? 0) - camera.Eye.Length)), waterOptics, CloudsEnabled ? air :
                air with { LowCloud = default, HighCloud = default }, new(1, detail, 0, 0));

        int tileCount = detail > 0 ? _visible.Length : 0;
        EnsureOffsetCapacity(tileCount);
        for (int i = 0; i < tileCount; i++)
        {
            Vector4 offset = new((_meshes[_visible[i]].Origin-camera.Eye).Float,0);
            MemoryMarshal.Write(_offsetData.AsSpan((int)(i*_stride)),in offset);
        }

        // Both terrain and clouds use the same conservative frustum and horizon tests.
        double innerRadius = PatchStream.OccludingRadius(planet);
        var visibility = new PlanetVisibility(camera,forward,right,up,aspect*tangent,tangent,innerRadius);
        CloudInstanceCount = 0;
        CloudTriangleCount = 0;
        if (detail > 0 && CloudsEnabled && frame.Liquid.W <= 0 && (_atmosphere.LowCloud.W > 0 || _atmosphere.HighCloud.W > 0))
        {
            var cloudVisibility = new PlanetVisibility(camera,forward,right,up,aspect*tangent+.055,tangent+.055,innerRadius);
            _clouds.Update(planet,camera,cloudVisibility,_atmosphere.LowCloud,_atmosphere.HighCloud,aspect);
            for (int i = 0; i < _cloudDrawCounts.Length; i++)
            {
                int count = _clouds.Write(_cloudData.AsSpan(CloudInstanceCount),camera.Eye,(CloudLod)i);
                _cloudDrawCounts[i] = (uint)count;
                CloudInstanceCount += count;
                CloudTriangleCount += (int)(_cloudVertices[i]/3)*count;
            }
        }

        _commands.Begin();
        _commands.UpdateBuffer(_frameBuffer,0,ref frame);
        WriteCelestialField(activeSystem, camera, forward, right, up, aspect*tangent, tangent, target.Height);
        if (tileCount > 0) _commands.UpdateBuffer<byte>(_offsetBuffer,0,_offsetData.AsSpan(0,(int)(_stride*tileCount)));
        if (CloudInstanceCount > 0) _commands.UpdateBuffer<CloudInstance>(_cloudInstances,0,_cloudData.AsSpan(0,CloudInstanceCount));
        _commands.SetFramebuffer(target);
        _commands.SetFullViewports();
        _commands.SetFullScissorRects();
        _commands.ClearColorTarget(0,RgbaFloat.Black);
        _commands.ClearDepthStencil(0);
        _commands.SetPipeline(_terrainPipeline);
        _commands.SetGraphicsResourceSet(0,_frameSet);
        DrawnTileCount = 0;
        TriangleCount = 0;
        for (int i = 0; i < tileCount; i++)
        {
            var tile = _meshes[_visible[i]];
            if (tile.Count == 0) continue;
            if (!visibility.Contains(tile.Origin-camera.Eye,tile.Radius)) continue;
            uint offset = (uint)i * _stride;
            _commands.SetGraphicsResourceSet(1,_offsetSet,1,ref offset);
            _commands.SetVertexBuffer(0,tile.Buffer);
            _commands.Draw(tile.Count);
            DrawnTileCount++;
            TriangleCount += (int)tile.Count / 3;
        }
        if (CloudInstanceCount > 0)
        {
            _commands.SetPipeline(_cloudPipeline);
            _commands.SetGraphicsResourceSet(0,_frameSet);
            _commands.SetVertexBuffer(0,_cloudMesh);
            _commands.SetVertexBuffer(1,_cloudInstances);
            uint firstInstance = 0;
            for (int i = 0; i < _cloudDrawCounts.Length; i++)
            {
                uint count = _cloudDrawCounts[i];
                if (count == 0) continue;
                _commands.Draw(_cloudVertices[i],count,_cloudFirstVertex[i],firstInstance);
                firstInstance += count;
            }
        }
        // The sky's early depth test skips fragments covered by the terrain or the surviving cloud dither.
        _commands.SetPipeline(_skyPipeline);
        _commands.SetGraphicsResourceSet(0,_frameSet);
        _commands.SetGraphicsResourceSet(1,_celestialSet);
        _commands.Draw(3);
        FinishFrame(overlay, color, staging);
    }

    private void WriteCelestialField(CelestialView system, PlanetCamera camera, Double3 forward, Double3 right,
        Double3 up, float tangentX, float tangentY, uint height)
    {
        int count = 0;
        foreach (var body in system.Objects.Span)
        {
            var offset = body.Center - camera.Eye;
            double distance = offset.Length;
            if (distance <= body.Radius) continue;
            var direction = offset / distance;
            double radius = body.Radius / distance;
            double depth = Double3.Dot(direction, forward);
            double margin = 2 * radius + .008;
            if (depth < -margin || Math.Abs(Double3.Dot(direction, up)) > depth * tangentY + margin ||
                Math.Abs(Double3.Dot(direction, right) + depth * camera.HorizontalOffset * tangentX) > depth * tangentX + margin)
                continue;
            if (count == _discCandidates.Length) break;
            var (sin, cos) = Math.SinCos(body.Rotation);
            _discCandidates[count++] = new(distance, new(new(direction.Float, (float)radius),
                new(body.ToStar.Float, body.Luminous ? 2 : body.Banded ? 1 : 0), new(body.Color, body.Seed),
                new((float)sin, (float)cos, AtmosphereEnabled && body.HasAtmosphere ? 1 : 0, 0)));
        }
        Array.Sort(_discCandidates, 0, count);
        for (int i = 0; i < count; i++) _skyDiscs[i] = _discCandidates[i].Disc;
        var info = new Vector4(count, 2 * tangentY / height, 0, 0);
        _commands.UpdateBuffer(_celestialBuffer, 0, ref info);
        if (count > 0) _commands.UpdateBuffer<SkyDisc>(_celestialBuffer, 16, _skyDiscs.AsSpan(0,count));
    }

    private void FinishFrame(Action<CommandList>? overlay, Texture? color, Texture? staging)
    {
        overlay?.Invoke(_commands);
        if (color is not null && staging is not null) _commands.CopyTexture(color,staging);
        _commands.End();
    }

    public void Capture(string path, PlanetCamera camera, float animationSeconds, Action<CommandList>? overlay = null,
        bool overlayOnly = false, bool measureOffscreen = false)
    {
        var factory = _device.ResourceFactory;
        var swap = _device.MainSwapchain.Framebuffer;
        uint width = swap.Width, height = swap.Height;
        var format = swap.ColorTargets[0].Target.Format;
        using var color = factory.CreateTexture(TextureDescription.Texture2D(width,height,1,1,format,TextureUsage.RenderTarget));
        using var depth = factory.CreateTexture(TextureDescription.Texture2D(width,height,1,1,
            swap.DepthTarget!.Value.Target.Format,TextureUsage.DepthStencil));
        using var staging = factory.CreateTexture(TextureDescription.Texture2D(width,height,1,1,format,TextureUsage.Staging));
        using var framebuffer = factory.CreateFramebuffer(new FramebufferDescription(depth,color));
        if (measureOffscreen)
        {
            const int frames = 48;
            Record(framebuffer, camera, animationSeconds, null);
            _device.SubmitCommands(_commands);
            _device.WaitForIdle();
            var timer = Stopwatch.StartNew();
            double cpuMilliseconds = 0;
            for (int i = 0; i < frames; i++)
            {
                long start = Stopwatch.GetTimestamp();
                Record(framebuffer, camera, animationSeconds, null);
                cpuMilliseconds += Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                _device.SubmitCommands(_commands);
                _device.WaitForIdle();
            }
            double total = timer.Elapsed.TotalMilliseconds;
            Console.WriteLine(FormattableString.Invariant(
                $"Offscreen recording + Vulkan execution: {total / frames:F2} ms/frame ({frames} frames)"));
            Console.WriteLine(FormattableString.Invariant(
                $"CPU recording {cpuMilliseconds / frames:F2} ms/frame · Vulkan submit and idle wait {(total - cpuMilliseconds) / frames:F2} ms/frame"));
        }
        Record(framebuffer,camera,animationSeconds,overlay,color,staging,overlayOnly);
        _device.SubmitCommands(_commands);
        _device.WaitForIdle();

        var map = _device.Map(staging,MapMode.Read);
        try
        {
            bool bgra = format is PixelFormat.B8_G8_R8_A8_UNorm or PixelFormat.B8_G8_R8_A8_UNorm_SRgb;
            using var file = File.Create(path);
            file.Write(System.Text.Encoding.ASCII.GetBytes($"P6\n{width} {height}\n255\n"));
            var source = new byte[width*4];
            var row = new byte[width*3];
            for (int y = 0; y < height; y++)
            {
                Marshal.Copy(map.Data + (int)(y*map.RowPitch),source,0,source.Length);
                for (int x = 0; x < width; x++)
                {
                    row[x*3] = source[x*4 + (bgra ? 2 : 0)];
                    row[x*3+1] = source[x*4+1];
                    row[x*3+2] = source[x*4 + (bgra ? 0 : 2)];
                }
                file.Write(row);
            }
        }
        finally { _device.Unmap(staging); }
    }

    public void Dispose()
    {
        CancelTileBuild();
        _device.WaitForIdle();
        foreach (var tile in _meshes.Values) tile.Buffer.Dispose();
        _terrainPipeline.Dispose();
        _skyPipeline.Dispose();
        _cloudPipeline.Dispose();
        _cloudMesh.Dispose();
        _cloudInstances.Dispose();
        _frameSet.Dispose();
        _offsetSet.Dispose();
        _celestialSet.Dispose();
        _frameLayout.Dispose();
        _offsetLayout.Dispose();
        _celestialLayout.Dispose();
        _frameBuffer.Dispose();
        _offsetBuffer.Dispose();
        _celestialBuffer.Dispose();
        _commands.Dispose();
    }
}


