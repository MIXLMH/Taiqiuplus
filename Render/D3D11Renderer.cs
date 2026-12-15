using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using Silk.NET.Core.Native;
using Silk.NET.Direct3D11;
using Silk.NET.DXGI;
using D3DFeatureLevel = Silk.NET.Core.Native.D3DFeatureLevel;
using D3DDriverType = Silk.NET.Core.Native.D3DDriverType;
using D3DPrimitiveTopology = Silk.NET.Core.Native.D3DPrimitiveTopology;
using D3D11Usage = Silk.NET.Direct3D11.Usage;

namespace Taiqiuplus;

/// <summary>
/// Silk.NET + Direct3D 11 渲染后端：一个动态顶点缓冲 + 一张图集，所有精灵都走同一条管线。
/// 设备创建时按 11_1 → 9_1 的 Feature Level 列表逐级降级，硬件失败后可再降级到 WARP 软件光栅化。
/// </summary>
public sealed unsafe class D3D11Renderer : IRenderer
{
    private const int MaxSprites = 2048;
    private const int VertexBytes = 32;         // float2 pos + float2 uv + float4 color
    private const uint SdkVersion = 7;          // D3D11_SDK_VERSION
    private const uint RenderTargetUsage = 0x20; // DXGI_USAGE_RENDER_TARGET_OUTPUT

    private static readonly Guid IidFactory2 = new("50c83a1c-e072-4c48-87b0-3630fa36a6d0");
    private static readonly Guid IidTexture2D = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");

    [StructLayout(LayoutKind.Sequential)]
    private struct Vertex
    {
        public float X, Y, U, V;
        public float R, G, B, A;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FrameConstants
    {
        public float ScreenW, ScreenH, Pad0, Pad1;
    }

    private struct GpuTexture
    {
        public ID3D11Texture2D* Texture;
        public ID3D11ShaderResourceView* View;
    }

    private readonly IntPtr _hwnd;
    private readonly Vertex[] _vertices = new Vertex[MaxSprites * 6];
    private readonly List<GpuTexture> _textures = new();
    private int _nextHandle = 1;
    private int _width;
    private int _height;
    private bool _disposed;

    private ID3D11Device* _device;
    private ID3D11DeviceContext* _context;
    private IDXGISwapChain1* _swapChain;
    private ID3D11RenderTargetView* _rtv;
    private ID3D11VertexShader* _vs;
    private ID3D11PixelShader* _ps;
    private ID3D11InputLayout* _inputLayout;
    private ID3D11Buffer* _vertexBuffer;
    private ID3D11Buffer* _constantBuffer;
    private ID3D11BlendState* _blendState;
    private ID3D11RasterizerState* _rasterizerState;
    private ID3D11SamplerState* _samplerState;
    private D3DFeatureLevel _featureLevel;

    public string Name { get; }
    public int Tier { get; }
    public bool IsLost { get; private set; }
    public int Width => _width;
    public int Height => _height;
    public string Diagnostics { get; private set; }

    private D3D11Renderer(IntPtr hwnd, string name, int tier, string diagnostics)
    {
        _hwnd = hwnd;
        Name = name;
        Tier = tier;
        Diagnostics = diagnostics;
    }

    // ————————————————————————— 创建 / 降级 —————————————————————————

    public static D3D11Renderer? TryCreate(IntPtr hwnd, int width, int height, QualityLevel quality,
        bool hardware, int tier, out string log)
    {
        var diag = new StringBuilder();
        log = string.Empty;
        D3D11Renderer? renderer = null;
        try
        {
            string name = hardware ? "Direct3D 11" : "Direct3D 11 (WARP 软件)";
            renderer = new D3D11Renderer(hwnd, name, tier, diag.ToString());
            if (renderer.Initialize(width, height, hardware, quality, diag))
            {
                log = diag.ToString();
                renderer.Diagnostics = log;
                return renderer;
            }
        }
        catch (Exception ex)
        {
            diag.AppendLine("初始化异常：" + ex.Message);
        }

        log = diag.ToString();
        renderer?.DisposeInternal();
        return null;
    }

    private bool Initialize(int width, int height, bool hardware, QualityLevel quality, StringBuilder diag)
    {
        _width = Math.Max(1, width);
        _height = Math.Max(1, height);

        // —— 1. 设备：Feature Level 11_1 → 9_1 逐级尝试 ——
        D3DFeatureLevel[] levels =
        {
            D3DFeatureLevel.Level111,
            D3DFeatureLevel.Level110,
            D3DFeatureLevel.Level101,
            D3DFeatureLevel.Level100,
            D3DFeatureLevel.Level93,
            D3DFeatureLevel.Level92,
            D3DFeatureLevel.Level91,
        };

        int hr;
        ID3D11Device* device = null;
        ID3D11DeviceContext* context = null;
        D3DFeatureLevel achieved = D3DFeatureLevel.Level91;

        fixed (D3DFeatureLevel* pLevels = levels)
        {
            hr = D3D11CreateDevice(
                null,
                hardware ? D3DDriverType.Hardware : D3DDriverType.Warp,
                IntPtr.Zero,
                (uint)CreateDeviceFlag.BgraSupport,
                pLevels,
                (uint)levels.Length,
                SdkVersion,
                &device,
                &achieved,
                &context);
        }

        if (hr < 0 || device == null || context == null)
        {
            diag.AppendLine($"{Name}: D3D11CreateDevice 失败 hr=0x{hr:X8}");
            return false;
        }

        _device = device;
        _context = context;
        _featureLevel = achieved;
        diag.AppendLine($"{Name}: 设备创建成功，FeatureLevel={FeatureLevelName(achieved)}");

        // —— 2. SwapChain ——
        IDXGIFactory2* factory = null;
        IntPtr factoryPtr = IntPtr.Zero;
        Guid iidFactory = IidFactory2;
        hr = CreateDXGIFactory2(0, &iidFactory, &factoryPtr);
        if (hr < 0 || factoryPtr == IntPtr.Zero)
        {
            diag.AppendLine("CreateDXGIFactory2 失败 hr=0x" + hr.ToString("X8"));
            return false;
        }
        factory = (IDXGIFactory2*)factoryPtr;

        var swapDesc = new SwapChainDesc1
        {
            Width = (uint)_width,
            Height = (uint)_height,
            Format = Format.FormatB8G8R8A8Unorm,
            Stereo = false,
            SampleDesc = new SampleDesc { Count = 1, Quality = 0 },
            BufferUsage = RenderTargetUsage,
            BufferCount = 1,
            Scaling = Scaling.ScalingStretch,
            SwapEffect = SwapEffect.SwapEffectDiscard,
            AlphaMode = AlphaMode.AlphaModeIgnore,
            Flags = 0,
        };

        IDXGISwapChain1* swap = null;
        hr = factory->CreateSwapChainForHwnd(
            (IUnknown*)_device, _hwnd, &swapDesc, null, null, &swap);
        Marshal.Release(factoryPtr);

        if (hr < 0 || swap == null)
        {
            diag.AppendLine("CreateSwapChainForHwnd 失败 hr=0x" + hr.ToString("X8"));
            return false;
        }
        _swapChain = swap;

        if (!CreateBackBufferViews(diag)) return false;

        // —— 3. 着色器 ——
        string vsTarget = _featureLevel >= D3DFeatureLevel.Level100 ? "vs_4_0" : "vs_4_0_level_9_1";
        string psTarget = _featureLevel >= D3DFeatureLevel.Level100 ? "ps_4_0" : "ps_4_0_level_9_1";

        IntPtr vsBlob = IntPtr.Zero;
        IntPtr psBlob = IntPtr.Zero;
        try
        {
            if (!CompileShader(ShaderSource.Vertex, "VSMain", vsTarget, out vsBlob, diag)) return false;
            if (!CompileShader(ShaderSource.Pixel, "PSMain", psTarget, out psBlob, diag)) return false;

            (IntPtr vsData, nuint vsSize) = BlobData(vsBlob);
            (IntPtr psData, nuint psSize) = BlobData(psBlob);
            void* vsCode = (void*)vsData;
            void* psCode = (void*)psData;

            ID3D11VertexShader* vs = null;
            hr = _device->CreateVertexShader(vsCode, vsSize, null, &vs);
            if (hr < 0) { diag.AppendLine("CreateVertexShader 失败 hr=0x" + hr.ToString("X8")); return false; }
            _vs = vs;

            ID3D11PixelShader* ps = null;
            hr = _device->CreatePixelShader(psCode, psSize, null, &ps);
            if (hr < 0) { diag.AppendLine("CreatePixelShader 失败 hr=0x" + hr.ToString("X8")); return false; }
            _ps = ps;

            var elements = stackalloc InputElementDesc[3];
            elements[0] = new InputElementDesc
            {
                SemanticName = (byte*)Marshal.StringToHGlobalAnsi("POSITION"),
                SemanticIndex = 0,
                Format = Format.FormatR32G32Float,
                InputSlot = 0,
                AlignedByteOffset = 0,
                InputSlotClass = InputClassification.InputPerVertexData,
                InstanceDataStepRate = 0,
            };
            elements[1] = new InputElementDesc
            {
                SemanticName = (byte*)Marshal.StringToHGlobalAnsi("TEXCOORD"),
                SemanticIndex = 0,
                Format = Format.FormatR32G32Float,
                InputSlot = 0,
                AlignedByteOffset = 8,
                InputSlotClass = InputClassification.InputPerVertexData,
                InstanceDataStepRate = 0,
            };
            elements[2] = new InputElementDesc
            {
                SemanticName = (byte*)Marshal.StringToHGlobalAnsi("COLOR"),
                SemanticIndex = 0,
                Format = Format.FormatR32G32B32A32Float,
                InputSlot = 0,
                AlignedByteOffset = 16,
                InputSlotClass = InputClassification.InputPerVertexData,
                InstanceDataStepRate = 0,
            };

            ID3D11InputLayout* layout = null;
            hr = _device->CreateInputLayout(elements, 3, vsCode, vsSize, &layout);
            for (int i = 0; i < 3; i++) Marshal.FreeHGlobal((IntPtr)elements[i].SemanticName);
            if (hr < 0) { diag.AppendLine("CreateInputLayout 失败 hr=0x" + hr.ToString("X8")); return false; }
            _inputLayout = layout;
        }
        finally
        {
            if (vsBlob != IntPtr.Zero) Marshal.Release(vsBlob);
            if (psBlob != IntPtr.Zero) Marshal.Release(psBlob);
        }

        // —— 4. 缓冲 ——
        var vbDesc = new BufferDesc
        {
            ByteWidth = (uint)(MaxSprites * 6 * VertexBytes),
            Usage = D3D11Usage.UsageDynamic,
            BindFlags = (uint)BindFlag.VertexBuffer,
            CPUAccessFlags = (uint)CpuAccessFlag.Write,
            MiscFlags = 0,
            StructureByteStride = 0,
        };
        ID3D11Buffer* vb = null;
        hr = _device->CreateBuffer(ref vbDesc, null, &vb);
        if (hr < 0) { diag.AppendLine("创建顶点缓冲失败 hr=0x" + hr.ToString("X8")); return false; }
        _vertexBuffer = vb;

        var cbDesc = new BufferDesc
        {
            ByteWidth = 16,
            Usage = D3D11Usage.UsageDefault,
            BindFlags = (uint)BindFlag.ConstantBuffer,
            CPUAccessFlags = 0,
            MiscFlags = 0,
            StructureByteStride = 0,
        };
        ID3D11Buffer* cb = null;
        hr = _device->CreateBuffer(ref cbDesc, null, &cb);
        if (hr < 0) { diag.AppendLine("创建常量缓冲失败 hr=0x" + hr.ToString("X8")); return false; }
        _constantBuffer = cb;

        // —— 5. 状态对象 ——
        var blend = new BlendDesc
        {
            AlphaToCoverageEnable = false,
            IndependentBlendEnable = false,
        };
        blend.RenderTarget[0] = new RenderTargetBlendDesc
        {
            BlendEnable = true,
            SrcBlend = Blend.BlendSrcAlpha,
            DestBlend = Blend.InvSrcAlpha,
            BlendOp = BlendOp.BlendOpAdd,
            SrcBlendAlpha = Blend.One,
            DestBlendAlpha = Blend.InvSrcAlpha,
            BlendOpAlpha = BlendOp.BlendOpAdd,
            RenderTargetWriteMask = 0x0F,
        };

        ID3D11BlendState* blendState = null;
        hr = _device->CreateBlendState(ref blend, &blendState);
        if (hr < 0) { diag.AppendLine("CreateBlendState 失败 hr=0x" + hr.ToString("X8")); return false; }
        _blendState = blendState;

        var raster = new RasterizerDesc
        {
            FillMode = FillMode.Solid,
            CullMode = CullMode.None,
            FrontCounterClockwise = false,
            DepthBias = 0,
            DepthBiasClamp = 0f,
            SlopeScaledDepthBias = 0f,
            DepthClipEnable = false,
            ScissorEnable = false,
            MultisampleEnable = false,
            AntialiasedLineEnable = false,
        };
        ID3D11RasterizerState* rasterState = null;
        hr = _device->CreateRasterizerState(ref raster, &rasterState);
        if (hr < 0) { diag.AppendLine("CreateRasterizerState 失败 hr=0x" + hr.ToString("X8")); return false; }
        _rasterizerState = rasterState;

        var sampler = new SamplerDesc
        {
            Filter = quality == QualityLevel.Low ? Filter.MinMagMipPoint : Filter.MinMagMipLinear,
            AddressU = TextureAddressMode.TextureAddressClamp,
            AddressV = TextureAddressMode.TextureAddressClamp,
            AddressW = TextureAddressMode.TextureAddressClamp,
            MipLODBias = 0f,
            MaxAnisotropy = 1,
            ComparisonFunc = ComparisonFunc.ComparisonAlways,
            MinLOD = 0f,
            MaxLOD = 1f,
        };
        sampler.BorderColor[0] = 0f;
        sampler.BorderColor[1] = 0f;
        sampler.BorderColor[2] = 0f;
        sampler.BorderColor[3] = 0f;

        ID3D11SamplerState* samplerState = null;
        hr = _device->CreateSamplerState(ref sampler, &samplerState);
        if (hr < 0) { diag.AppendLine("CreateSamplerState 失败 hr=0x" + hr.ToString("X8")); return false; }
        _samplerState = samplerState;

        diag.AppendLine($"{Name}: 管线创建完成 {_width}x{_height}，画质={quality}");
        return true;
    }

    private bool CreateBackBufferViews(StringBuilder? diag)
    {
        ReleaseRtv();
        if (_swapChain == null) return false;

        ID3D11Texture2D* backBuffer = null;
        Guid iid = IidTexture2D;
        int hr = _swapChain->GetBuffer(0, &iid, (void**)&backBuffer);
        if (hr < 0 || backBuffer == null)
        {
            diag?.AppendLine("GetBuffer 失败 hr=0x" + hr.ToString("X8"));
            return false;
        }

        ID3D11RenderTargetView* rtv = null;
        hr = _device->CreateRenderTargetView((ID3D11Resource*)backBuffer, null, &rtv);
        Marshal.Release((IntPtr)backBuffer);
        if (hr < 0 || rtv == null)
        {
            diag?.AppendLine("CreateRenderTargetView 失败 hr=0x" + hr.ToString("X8"));
            return false;
        }

        _rtv = rtv;
        return true;
    }

    // ————————————————————————— 纹理 —————————————————————————

    public int CreateTexture(int width, int height, byte[] bgra, bool linearFilter)
    {
        if (_disposed || _device == null) return 0;
        width = Math.Max(1, width);
        height = Math.Max(1, height);
        if (bgra.Length < width * height * 4) return 0;

        var desc = new Texture2DDesc
        {
            Width = (uint)width,
            Height = (uint)height,
            MipLevels = 1,
            ArraySize = 1,
            Format = Format.FormatB8G8R8A8Unorm,
            SampleDesc = new SampleDesc { Count = 1, Quality = 0 },
            Usage = D3D11Usage.UsageImmutable,
            BindFlags = (uint)BindFlag.ShaderResource,
            CPUAccessFlags = 0,
            MiscFlags = 0,
        };

        ID3D11Texture2D* texture = null;
        int hr;
        fixed (byte* p = bgra)
        {
            var data = new SubresourceData
            {
                PSysMem = p,
                SysMemPitch = (uint)(width * 4),
                SysMemSlicePitch = (uint)(width * height * 4),
            };
            hr = _device->CreateTexture2D(ref desc, ref data, &texture);
        }

        if (hr < 0 || texture == null)
        {
            Log.Write($"CreateTexture2D 失败 {width}x{height} hr=0x{hr:X8}");
            return 0;
        }

        ID3D11ShaderResourceView* view = null;
        hr = _device->CreateShaderResourceView((ID3D11Resource*)texture, null, &view);
        if (hr < 0 || view == null)
        {
            Marshal.Release((IntPtr)texture);
            return 0;
        }

        _textures.Add(new GpuTexture { Texture = texture, View = view });
        return _nextHandle++;
    }

    public void ReleaseTexture(int handle)
    {
        int index = handle - 1;
        if (index < 0 || index >= _textures.Count) return;
        GpuTexture t = _textures[index];
        if (t.View != null) Marshal.Release((IntPtr)t.View);
        if (t.Texture != null) Marshal.Release((IntPtr)t.Texture);
        _textures[index] = default;
    }

    // ————————————————————————— 每帧 —————————————————————————

    public void BeginFrame(uint clearArgb)
    {
        if (_disposed || _rtv == null || _context == null || _swapChain == null) return;

        var color = stackalloc float[4];
        color[0] = ((clearArgb >> 16) & 0xFF) / 255f;
        color[1] = ((clearArgb >> 8) & 0xFF) / 255f;
        color[2] = (clearArgb & 0xFF) / 255f;
        color[3] = 1f;

        ID3D11RenderTargetView* rtv = _rtv;
        _context->OMSetRenderTargets(1, &rtv, null);
        _context->ClearRenderTargetView(rtv, color);

        var viewport = new Viewport
        {
            TopLeftX = 0,
            TopLeftY = 0,
            Width = _width,
            Height = _height,
            MinDepth = 0f,
            MaxDepth = 1f,
        };
        _context->RSSetViewports(1, &viewport);

        var constants = new FrameConstants
        {
            ScreenW = _width,
            ScreenH = _height,
            Pad0 = 0f,
            Pad1 = 0f,
        };
        _context->UpdateSubresource((ID3D11Resource*)_constantBuffer, 0, null, &constants, 0, 0);
    }

    public void Draw(List<Sprite2D> sprites)
    {
        if (_disposed || _context == null || sprites.Count == 0) return;

        int vertexCount = 0;
        var batches = new List<(int Texture, int Start, int Count)>();
        int batchStart = 0;
        int batchTexture = -1;

        // 每个四边形固定写 6 个顶点：0,1,2 + 0,2,3（两个三角形）
        ReadOnlySpan<int> order = stackalloc int[6] { 0, 1, 2, 0, 2, 3 };
        Span<(float x, float y, float u, float v)> corners = stackalloc (float, float, float, float)[4];

        foreach (Sprite2D s in sprites)
        {
            if (vertexCount + 6 > _vertices.Length) break;

            float halfW = s.W * 0.5f;
            float halfH = s.H * 0.5f;
            float cx = s.X + halfW;
            float cy = s.Y + halfH;

            float cos = 1f, sin = 0f;
            if (MathF.Abs(s.Rotation) > 0.0001f)
            {
                cos = MathF.Cos(s.Rotation);
                sin = MathF.Sin(s.Rotation);
            }

            float u0 = s.SrcU, v0 = s.SrcV;
            float u1 = s.SrcU + s.SrcW, v1 = s.SrcV + s.SrcH;

            corners[0] = (s.X, s.Y, u0, v0);
            corners[1] = (s.X + s.W, s.Y, u1, v0);
            corners[2] = (s.X + s.W, s.Y + s.H, u1, v1);
            corners[3] = (s.X, s.Y + s.H, u0, v1);

            float r = ((s.Tint >> 16) & 0xFF) / 255f;
            float g = ((s.Tint >> 8) & 0xFF) / 255f;
            float b = (s.Tint & 0xFF) / 255f;
            float a = ((s.Tint >> 24) & 0xFF) / 255f;

            int baseIndex = vertexCount;

            for (int k = 0; k < 6; k++)
            {
                (float x, float y, float u, float v) = corners[order[k]];
                float dx = x - cx;
                float dy = y - cy;
                _vertices[vertexCount++] = new Vertex
                {
                    X = cx + dx * cos - dy * sin,
                    Y = cy + dx * sin + dy * cos,
                    U = u,
                    V = v,
                    R = r,
                    G = g,
                    B = b,
                    A = a,
                };
            }

            if (s.Texture != batchTexture)
            {
                if (batchTexture >= 0)
                {
                    batches.Add((batchTexture, batchStart, baseIndex - batchStart));
                }
                batchTexture = s.Texture;
                batchStart = baseIndex;
            }
        }

        if (batchTexture >= 0 && vertexCount > batchStart)
        {
            batches.Add((batchTexture, batchStart, vertexCount - batchStart));
        }

        if (vertexCount == 0) return;

        // dynamic 缓冲只能用 Map/Unmap 写入；UpdateSubresource 对 dynamic 资源无效
        MappedSubresource mapped = default;
        int mapHr = _context->Map((ID3D11Resource*)_vertexBuffer, 0,
            Silk.NET.Direct3D11.Map.MapWriteDiscard, 0, &mapped);
        if (mapHr < 0 || mapped.PData == null)
        {
            Log.Write($"顶点缓冲 Map 失败 hr=0x{mapHr:X8}");
            return;
        }

        fixed (Vertex* pVertices = _vertices)
        {
            long copyBytes = (long)vertexCount * VertexBytes;
            Buffer.MemoryCopy(pVertices, mapped.PData, copyBytes, copyBytes);
        }
        _context->Unmap((ID3D11Resource*)_vertexBuffer, 0);

        _context->IASetInputLayout(_inputLayout);
        _context->IASetPrimitiveTopology(D3DPrimitiveTopology.D3D11PrimitiveTopologyTrianglelist);
        _context->VSSetShader(_vs, null, 0);
        _context->PSSetShader(_ps, null, 0);

        ID3D11Buffer* cb = _constantBuffer;
        _context->VSSetConstantBuffers(0, 1, &cb);
        _context->PSSetConstantBuffers(0, 1, &cb);

        ID3D11SamplerState* sampler = _samplerState;
        _context->PSSetSamplers(0, 1, &sampler);

        _context->OMSetBlendState(_blendState, null, 0xFFFFFFFF);
        _context->RSSetState(_rasterizerState);

        uint stride = VertexBytes;
        foreach ((int texture, int start, int count) in batches)
        {
            int index = texture - 1;
            if (index < 0 || index >= _textures.Count) continue;
            ID3D11ShaderResourceView* view = _textures[index].View;
            if (view == null) continue;

            uint offset = (uint)(start * VertexBytes);
            ID3D11Buffer* vb = _vertexBuffer;
            _context->IASetVertexBuffers(0, 1, &vb, &stride, &offset);
            _context->PSSetShaderResources(0, 1, &view);
            _context->Draw((uint)count, 0);
        }
    }

    public void EndFrame()
    {
        if (_disposed || _swapChain == null) return;
        int hr = _swapChain->Present(0, 0);
        if (hr == unchecked((int)0x887A0005) || hr == unchecked((int)0x887A0007))
        {
            IsLost = true;
            Log.Write("设备丢失/重置，hr=0x" + hr.ToString("X8"));
        }
    }

    public void Resize(int width, int height)
    {
        if (_disposed || _swapChain == null) return;
        width = Math.Max(1, width);
        height = Math.Max(1, height);
        if (width == _width && height == _height) return;

        _width = width;
        _height = height;

        ReleaseRtv();
        int hr = _swapChain->ResizeBuffers(1, (uint)width, (uint)height, Format.FormatB8G8R8A8Unorm, 0);
        if (hr < 0)
        {
            Log.Write($"ResizeBuffers 失败 hr=0x{hr:X8}");
            IsLost = true;
            return;
        }

        if (!CreateBackBufferViews(null)) IsLost = true;
    }

    // ————————————————————————— 着色器编译 —————————————————————————

    private static bool CompileShader(string source, string entry, string target,
        out IntPtr outBlob, StringBuilder diag)
    {
        outBlob = IntPtr.Zero;
        byte[] bytes = Encoding.ASCII.GetBytes(source);
        IntPtr blob = IntPtr.Zero;
        IntPtr errors = IntPtr.Zero;
        int hr;
        fixed (byte* pSource = bytes)
        {
            hr = D3DCompile(pSource, (nuint)bytes.Length, "taiqiu.hlsl", null, null,
                entry, target, 0, 0, &blob, &errors);
        }

        if (hr < 0 || blob == IntPtr.Zero)
        {
            string message = "编译着色器失败 " + entry + "/" + target + $" hr=0x{hr:X8}";
            if (errors != IntPtr.Zero)
            {
                (IntPtr errText, nuint errLen) = BlobData(errors);
                if (errText != IntPtr.Zero && errLen > 0)
                {
                    message += "：" + Marshal.PtrToStringAnsi(errText, (int)errLen);
                }
                Marshal.Release(errors);
            }
            diag.AppendLine(message);
            return false;
        }

        if (errors != IntPtr.Zero) Marshal.Release(errors);
        outBlob = blob;
        return true;
    }

    /// <summary>直接读 ID3DBlob 的虚表（Silk.NET 没有导出 ID3DBlob 类型）。</summary>
    private static (IntPtr data, nuint size) BlobData(IntPtr blob)
    {
        if (blob == IntPtr.Zero) return (IntPtr.Zero, 0);
        void** vtbl = *(void***)blob;
        var getPointer = (delegate* unmanaged[Stdcall]<IntPtr, void*>)vtbl[3];
        var getSize = (delegate* unmanaged[Stdcall]<IntPtr, nuint>)vtbl[4];
        return ((IntPtr)getPointer(blob), getSize(blob));
    }

    private static string FeatureLevelName(D3DFeatureLevel level) => level switch
    {
        D3DFeatureLevel.Level111 => "11_1",
        D3DFeatureLevel.Level110 => "11_0",
        D3DFeatureLevel.Level101 => "10_1",
        D3DFeatureLevel.Level100 => "10_0",
        D3DFeatureLevel.Level93 => "9_3",
        D3DFeatureLevel.Level92 => "9_2",
        D3DFeatureLevel.Level91 => "9_1",
        _ => level.ToString(),
    };

    public string FeatureLevel => FeatureLevelName(_featureLevel);

    // ————————————————————————— 释放 —————————————————————————

    private void ReleaseRtv()
    {
        if (_rtv != null)
        {
            Marshal.Release((IntPtr)_rtv);
            _rtv = null;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        DisposeInternal();
    }

    private void DisposeInternal()
    {
        for (int i = 0; i < _textures.Count; i++)
        {
            if (_textures[i].View != null) Marshal.Release((IntPtr)_textures[i].View);
            if (_textures[i].Texture != null) Marshal.Release((IntPtr)_textures[i].Texture);
        }
        _textures.Clear();

        ReleaseRtv();
        if (_samplerState != null) { Marshal.Release((IntPtr)_samplerState); _samplerState = null; }
        if (_rasterizerState != null) { Marshal.Release((IntPtr)_rasterizerState); _rasterizerState = null; }
        if (_blendState != null) { Marshal.Release((IntPtr)_blendState); _blendState = null; }
        if (_constantBuffer != null) { Marshal.Release((IntPtr)_constantBuffer); _constantBuffer = null; }
        if (_vertexBuffer != null) { Marshal.Release((IntPtr)_vertexBuffer); _vertexBuffer = null; }
        if (_inputLayout != null) { Marshal.Release((IntPtr)_inputLayout); _inputLayout = null; }
        if (_ps != null) { Marshal.Release((IntPtr)_ps); _ps = null; }
        if (_vs != null) { Marshal.Release((IntPtr)_vs); _vs = null; }
        if (_swapChain != null)
        {
            // 切回窗口模式再释放，避免部分驱动残留全屏状态
            _swapChain->SetFullscreenState(false, null);
            Marshal.Release((IntPtr)_swapChain);
            _swapChain = null;
        }
        if (_context != null)
        {
            _context->ClearState();
            _context->Flush();
            Marshal.Release((IntPtr)_context);
            _context = null;
        }
        if (_device != null)
        {
            Marshal.Release((IntPtr)_device);
            _device = null;
        }
    }

    // ————————————————————————— P/Invoke —————————————————————————

    [DllImport("d3d11.dll", ExactSpelling = true)]
    private static extern int D3D11CreateDevice(
        IDXGIAdapter* pAdapter,
        D3DDriverType DriverType,
        IntPtr Software,
        uint Flags,
        D3DFeatureLevel* pFeatureLevels,
        uint FeatureLevels,
        uint SDKVersion,
        ID3D11Device** ppDevice,
        D3DFeatureLevel* pFeatureLevel,
        ID3D11DeviceContext** ppImmediateContext);

    [DllImport("dxgi.dll", ExactSpelling = true)]
    private static extern int CreateDXGIFactory2(uint Flags, Guid* riid, IntPtr* ppFactory);

    [DllImport("d3dcompiler_47.dll", ExactSpelling = true, CharSet = CharSet.Ansi)]
    private static extern int D3DCompile(
        byte* pSrcData,
        nuint SrcDataSize,
        [MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPStr)] string? pSourceName,
        void* pDefines,
        void* pInclude,
        [MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPStr)] string pEntrypoint,
        [MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPStr)] string pTarget,
        uint Flags1,
        uint Flags2,
        IntPtr* ppCode,
        IntPtr* ppErrorMsgs);
}

internal static class ShaderSource
{
    public const string Vertex = @"
cbuffer Frame : register(b0)
{
    float2 ScreenSize;
    float2 Pad;
};

struct VSInput
{
    float2 pos : POSITION;
    float2 uv  : TEXCOORD0;
    float4 col : COLOR0;
};

struct VSOutput
{
    float4 pos : SV_POSITION;
    float2 uv  : TEXCOORD0;
    float4 col : COLOR0;
};

VSOutput VSMain(VSInput input)
{
    VSOutput o;
    o.pos = float4(input.pos.x / ScreenSize.x * 2.0 - 1.0,
                   1.0 - input.pos.y / ScreenSize.y * 2.0,
                   0.0, 1.0);
    o.uv = input.uv;
    o.col = input.col;
    return o;
}
";

    public const string Pixel = @"
Texture2D Diffuse : register(t0);
SamplerState LinearSampler : register(s0);

struct VSOutput
{
    float4 pos : SV_POSITION;
    float2 uv  : TEXCOORD0;
    float4 col : COLOR0;
};

float4 PSMain(VSOutput input) : SV_TARGET
{
    return Diffuse.Sample(LinearSampler, input.uv) * input.col;
}
";
}
