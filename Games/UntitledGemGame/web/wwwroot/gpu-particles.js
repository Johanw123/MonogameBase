// The browser's half of GpuParticleGlRenderer (web/GpuParticleGlRenderer.cs).
//
// MonoGame's WebGL2 platform cannot give a vertex shader its textures yet, so the particle
// quads are drawn here, on the game's own WebGL2 context. Just before draw() the game binds
// the two state textures to texture units 0 and 1 with an ordinary MonoGame draw. The
// program and vertex array that were current are put back afterwards: MonoGame remembers
// what it bound and does not bind it again.
export function createParticleRenderers(canvas) {
    const renderers = new Map();
    const matrix64 = new Float64Array(16);
    const matrix = new Float32Array(16);
    let slots = new Int32Array(64);
    let nextHandle = 1;
    let gl = null;
    // Asking for the context type the game created returns that same context.
    const context = () => gl ??= rememberFramebufferStatus(canvas.getContext("webgl2"));

    return {
        // The simulation renders to float textures, which WebGL2 only allows with this
        // extension. Asked on a spare canvas: asking the game's canvas before the game has
        // made its context would create that context with the wrong settings.
        supported() {
            const probe = document.createElement("canvas").getContext("webgl2");
            const supported = !!probe?.getExtension("EXT_color_buffer_float");
            probe?.getExtension("WEBGL_lose_context")?.loseContext();
            return supported;
        },

        create(vertexSource, fragmentSource) {
            const gl = context();
            const program = gl.createProgram();
            const shaders = [];
            try {
                for (const [type, source] of [[gl.VERTEX_SHADER, vertexSource], [gl.FRAGMENT_SHADER, fragmentSource]]) {
                    const shader = gl.createShader(type);
                    shaders.push(shader);
                    gl.shaderSource(shader, source);
                    gl.compileShader(shader);
                    gl.attachShader(program, shader);
                }
                gl.linkProgram(program);
                if (!gl.getProgramParameter(program, gl.LINK_STATUS)) {
                    const logs = [gl.getProgramInfoLog(program), ...shaders.map(shader => gl.getShaderInfoLog(shader))];
                    throw new Error("GPU particle shaders failed: " + logs.filter(Boolean).join("\n"));
                }
            } catch (error) {
                gl.deleteProgram(program);
                throw error;
            } finally {
                for (const shader of shaders) gl.deleteShader(shader);
            }

            const current = gl.getParameter(gl.CURRENT_PROGRAM);
            gl.useProgram(program);
            gl.uniform1i(gl.getUniformLocation(program, "PositionMap"), 0);
            gl.uniform1i(gl.getUniformLocation(program, "VelocityMap"), 1);
            gl.useProgram(current);

            const handle = nextHandle++;
            renderers.set(handle, {
                program,
                // The shader works out each corner from the vertex and instance numbers alone.
                vertexArray: gl.createVertexArray(),
                viewProjection: gl.getUniformLocation(program, "ViewProjection"),
                stateSize: gl.getUniformLocation(program, "StateSize"),
                targetY: gl.getUniformLocation(program, "TargetY"),
                firstSlot: gl.getUniformLocation(program, "FirstSlot")
            });
            return handle;
        },

        // slotsView holds pairs: the first slot of a run of particles, then how many.
        draw(handle, matrixView, stateSize, targetY, slotsView) {
            const renderer = renderers.get(handle);
            if (!renderer) return;
            const gl = context();
            const count = slotsView.length;
            if (slots.length < count) slots = new Int32Array(count * 2);
            slotsView.copyTo(slots);
            matrixView.copyTo(matrix64);
            matrix.set(matrix64);

            const program = gl.getParameter(gl.CURRENT_PROGRAM);
            const vertexArray = gl.getParameter(gl.VERTEX_ARRAY_BINDING);
            gl.useProgram(renderer.program);
            gl.bindVertexArray(renderer.vertexArray);
            // XNA matrices are row-major; WebGL reads these as the transposed column-major matrix.
            gl.uniformMatrix4fv(renderer.viewProjection, false, matrix);
            gl.uniform1i(renderer.stateSize, stateSize);
            gl.uniform1f(renderer.targetY, targetY);
            for (let i = 0; i < count; i += 2) {
                gl.uniform1i(renderer.firstSlot, slots[i]);
                gl.drawArraysInstanced(gl.TRIANGLE_STRIP, 0, 4, slots[i + 1]);
            }
            gl.bindVertexArray(vertexArray);
            gl.useProgram(program);
        },

        release(handle) {
            const renderer = renderers.get(handle);
            if (!renderer) return;
            renderers.delete(handle);
            const gl = context();
            gl.deleteVertexArray(renderer.vertexArray);
            gl.deleteProgram(renderer.program);
        }
    };
}

// The simulation writes two render targets at once. Each time such a pair is bound,
// MonoGame's WebGL2 platform attaches the textures again and asks whether the framebuffer
// is complete. The browser has to ask its GPU process, and the frame waits for the answer:
// 0.35 ms per bind on a fast desktop, twice per frame, and longer when the GPU is busy.
// The answer cannot change while the attachments and their storage stay the same, so
// complete combinations are remembered here and answered without asking.
function rememberFramebufferStatus(gl) {
    const names = new WeakMap();        // texture or renderbuffer -> number
    const attachments = new WeakMap();  // framebuffer -> Map(attachment point -> what is attached)
    const complete = new WeakMap();     // framebuffer -> combinations known complete, and for which storage
    const bound = { draw: gl.getParameter(gl.DRAW_FRAMEBUFFER_BINDING), read: gl.getParameter(gl.READ_FRAMEBUFFER_BINDING) };
    let nextName = 1;
    let storage = 0;                    // counts storage changes, which can change the answer

    const nameOf = object => {
        let name = names.get(object);
        if (!name) names.set(object, name = nextName++);
        return name;
    };
    const framebufferFor = target => target === gl.READ_FRAMEBUFFER ? bound.read : bound.draw;
    const attach = (target, point, attached) => {
        const framebuffer = framebufferFor(target);
        if (!framebuffer) return;
        let points = attachments.get(framebuffer);
        if (!points) attachments.set(framebuffer, points = new Map());
        if (attached) points.set(point, attached);
        else points.delete(point);
    };
    const combination = framebuffer => {
        const points = attachments.get(framebuffer);
        if (!points) return null;
        let text = "";
        for (const point of [...points.keys()].sort((a, b) => a - b)) text += `|${point}=${points.get(point)}`;
        return text;
    };
    const wrap = (name, before) => {
        const original = gl[name];
        gl[name] = function (...args) {
            before(...args);
            return original.apply(gl, args);
        };
    };

    wrap("bindFramebuffer", (target, framebuffer) => {
        if (target !== gl.READ_FRAMEBUFFER) bound.draw = framebuffer;
        if (target !== gl.DRAW_FRAMEBUFFER) bound.read = framebuffer;
    });
    wrap("framebufferTexture2D", (target, point, face, texture, level) =>
        attach(target, point, texture && `t${nameOf(texture)}:${face}:${level}`));
    wrap("framebufferTextureLayer", (target, point, texture, level, layer) =>
        attach(target, point, texture && `l${nameOf(texture)}:${level}:${layer}`));
    wrap("framebufferRenderbuffer", (target, point, kind, renderbuffer) =>
        attach(target, point, renderbuffer && `r${nameOf(renderbuffer)}`));
    for (const name of ["texImage2D", "texStorage2D", "texImage3D", "texStorage3D", "compressedTexImage2D",
        "copyTexImage2D", "renderbufferStorage", "renderbufferStorageMultisample"])
        wrap(name, () => { storage++; });

    const check = gl.checkFramebufferStatus;
    gl.checkFramebufferStatus = function (target) {
        const framebuffer = framebufferFor(target);
        const known = framebuffer && combination(framebuffer);
        let remembered = known && complete.get(framebuffer);
        if (remembered?.storage === storage && remembered.combinations.has(known)) return gl.FRAMEBUFFER_COMPLETE;
        const status = check.call(gl, target);
        if (known && status === gl.FRAMEBUFFER_COMPLETE) {
            if (remembered?.storage !== storage) complete.set(framebuffer, remembered = { storage, combinations: new Set() });
            remembered.combinations.add(known);
        }
        return status;
    };
    return gl;
}
