import {beforeEach, describe, expect, it} from "vitest";
import {initialStreamState, streamReducer, type StreamState} from "./streamReducer";
import {useChatStore} from "@/lib/hooks/useChatStore";
import type {ChatErrorInfo} from "./errors";

const ID_U = "0199aaaa-bbbb-7ccc-8ddd-eeeeffff0001";
const ID_A = "0199aaaa-bbbb-7ccc-8ddd-eeeeffff0002";
const err: ChatErrorInfo = {kind: "server", title: "t", description: "d"};

function begun(): StreamState {
    return streamReducer(initialStreamState, {
        type: "begin", streamId: "s1", topicId: "t1", userText: "hello", modelId: "m", regenerateOf: null,
    });
}

describe("streamReducer", () => {
    it("begin enters streaming with an empty draft waiting for the first delta", () => {
        const s = begun();
        expect(s).toMatchObject({status: "streaming", draftActive: true, waitingFirstDelta: true, text: "", userText: "hello", topicId: "t1"});
    });

    it("start records ids; delta appends text and clears the loading flag", () => {
        let s = begun();
        s = streamReducer(s, {type: "start", streamId: "s1", userMessageId: ID_U, assistantMessageId: ID_A, modelId: "m"});
        s = streamReducer(s, {type: "delta", streamId: "s1", text: "Hel"});
        s = streamReducer(s, {type: "delta", streamId: "s1", text: "lo"});
        expect(s).toMatchObject({userMessageId: ID_U, assistantMessageId: ID_A, text: "Hello", waitingFirstDelta: false});
    });

    it("done goes idle but keeps the draft visible until reset", () => {
        const s = streamReducer(begun(), {type: "done", streamId: "s1"});
        expect(s).toMatchObject({status: "idle", draftActive: true, outcome: "done"});
        expect(streamReducer(s, {type: "reset"})).toEqual(initialStreamState);
    });

    it("stopped keeps partial text", () => {
        let s = streamReducer(begun(), {type: "delta", streamId: "s1", text: "par"});
        s = streamReducer(s, {type: "stopped", streamId: "s1"});
        expect(s).toMatchObject({status: "idle", outcome: "stopped", text: "par", draftActive: true});
    });

    it("interrupted keeps partial text and the error", () => {
        let s = streamReducer(begun(), {type: "delta", streamId: "s1", text: "par"});
        s = streamReducer(s, {type: "interrupted", streamId: "s1", error: err});
        expect(s).toMatchObject({status: "error", outcome: "interrupted", text: "par", error: err, draftActive: true});
    });

    it("discard drops the draft of the current stream only", () => {
        expect(streamReducer(begun(), {type: "discard", streamId: "s1"})).toEqual(initialStreamState);
        const stale = begun();
        expect(streamReducer(stale, {type: "discard", streamId: "old"})).toBe(stale);
    });

    it("startFailed hides the draft and records the error", () => {
        const s = streamReducer(begun(), {type: "startFailed", streamId: "s1", error: err});
        expect(s).toMatchObject({status: "error", draftActive: false, error: err});
    });

    it("ignores actions from a stale stream", () => {
        const s = begun();
        expect(streamReducer(s, {type: "delta", streamId: "OLD", text: "x"})).toBe(s);
        expect(streamReducer(s, {type: "stopped", streamId: "OLD"})).toBe(s);
    });

    it("begin for a regenerate remembers the target user message", () => {
        const s = streamReducer(initialStreamState, {
            type: "begin", streamId: "s2", topicId: "t1", userText: "", modelId: "m", regenerateOf: ID_U,
        });
        expect(s.regenerateOf).toBe(ID_U);
    });
});

describe("useChatStore", () => {
    beforeEach(() => {
        useChatStore.setState({...initialStreamState, pendingStart: null});
    });

    it("dispatch applies the reducer", () => {
        useChatStore.getState().dispatch({type: "begin", streamId: "s", topicId: "t", userText: "q", modelId: "m", regenerateOf: null});
        expect(useChatStore.getState().status).toBe("streaming");
    });

    it("takePendingStart returns the queued start once, and only for the matching topic", () => {
        const store = useChatStore.getState();
        store.queueStart({topicId: "t1", content: "hi", modelId: "m", webSearch: false});
        expect(useChatStore.getState().takePendingStart("other")).toBeNull();
        expect(useChatStore.getState().takePendingStart("t1")).toEqual({topicId: "t1", content: "hi", modelId: "m", webSearch: false});
        expect(useChatStore.getState().takePendingStart("t1")).toBeNull();
    });
});

describe("streamReducer web search", () => {
    it("toolStart adds a running step and keeps waiting for the first delta", () => {
        const s = streamReducer(begun(), {type: "toolStart", streamId: "s1", id: "c1", query: "dotnet"});
        expect(s.searches).toEqual([{id: "c1", query: "dotnet", status: "running", sources: []}]);
        expect(s.waitingFirstDelta).toBe(true);
    });

    it("toolEnd completes the matching step with its sources", () => {
        const sources = [{title: "T", url: "https://a.example/x", snippet: "s"}];
        let s = streamReducer(begun(), {type: "toolStart", streamId: "s1", id: "c1", query: "dotnet"});
        s = streamReducer(s, {type: "toolEnd", streamId: "s1", id: "c1", sources, failed: false});
        expect(s.searches).toEqual([{id: "c1", query: "dotnet", status: "done", sources}]);
    });

    it("toolEnd with failed marks the step failed", () => {
        let s = streamReducer(begun(), {type: "toolStart", streamId: "s1", id: "c1", query: "q"});
        s = streamReducer(s, {type: "toolEnd", streamId: "s1", id: "c1", sources: [], failed: true});
        expect(s.searches[0].status).toBe("failed");
    });

    it("ignores tool actions from a stale stream and resets on begin", () => {
        let s = streamReducer(begun(), {type: "toolStart", streamId: "old", id: "c1", query: "q"});
        expect(s.searches).toEqual([]);
        s = streamReducer(s, {type: "toolStart", streamId: "s1", id: "c1", query: "q"});
        s = streamReducer(s, {type: "begin", streamId: "s2", topicId: "t1", userText: "x", modelId: "m", regenerateOf: null});
        expect(s.searches).toEqual([]);
    });
});

describe("useChatStore web search toggle", () => {
    it("defaults to off, can be toggled, and survives a stream reset", () => {
        expect(useChatStore.getState().webSearch).toBe(false);
        useChatStore.getState().setWebSearch(true);
        useChatStore.getState().dispatch({type: "reset"});
        expect(useChatStore.getState().webSearch).toBe(true);
        useChatStore.getState().setWebSearch(false);
    });
});

describe("streamReducer ends running search steps", () => {
    function withRunningSearch(): StreamState {
        return streamReducer(begun(), {type: "toolStart", streamId: "s1", id: "c1", query: "dotnet"});
    }

    it("done marks running steps failed", () => {
        const s = streamReducer(withRunningSearch(), {type: "done", streamId: "s1"});
        expect(s.searches[0].status).toBe("failed");
    });

    it("stopped marks running steps failed", () => {
        const s = streamReducer(withRunningSearch(), {type: "stopped", streamId: "s1"});
        expect(s.searches[0].status).toBe("failed");
    });

    it("interrupted marks running steps failed", () => {
        const s = streamReducer(withRunningSearch(), {type: "interrupted", streamId: "s1", error: err});
        expect(s.searches[0].status).toBe("failed");
    });

    it("startFailed marks running steps failed", () => {
        const s = streamReducer(withRunningSearch(), {type: "startFailed", streamId: "s1", error: err});
        expect(s.searches[0].status).toBe("failed");
    });

    it("leaves already finished steps untouched", () => {
        let s = withRunningSearch();
        s = streamReducer(s, {type: "toolEnd", streamId: "s1", id: "c1", sources: [], failed: false});
        s = streamReducer(s, {type: "toolStart", streamId: "s1", id: "c2", query: "other"});
        s = streamReducer(s, {type: "done", streamId: "s1"});
        expect(s.searches.map(step => step.status)).toEqual(["done", "failed"]);
    });
});
