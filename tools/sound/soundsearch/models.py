"""Audio models: sound and words to vectors in one space. Only this file knows them; it needs the environment (README,
"Setup"). Weights are safetensors at a pinned revision, read from the data folder's data/hf (or HF_HOME) and never fetched here."""
import os

from . import config

if config.home(needed=False):
    os.environ.setdefault('HF_HOME', str(config.home() / 'data' / 'hf'))
os.environ['HF_HUB_OFFLINE'] = '1'
os.environ['HF_HUB_DISABLE_TELEMETRY'] = '1'


def _file(repo, revision, name):
    from huggingface_hub import hf_hub_download
    return hf_hub_download(repo, name, revision=revision, local_files_only=True)


def be_modest(gigabytes=11):
    """The PC is in use: this process gives way to others and never takes more GPU memory than this."""
    import ctypes

    import torch
    if os.name == 'nt':
        kernel = ctypes.windll.kernel32
        kernel.GetCurrentProcess.restype = ctypes.c_void_p
        kernel.SetPriorityClass(ctypes.c_void_p(kernel.GetCurrentProcess()), 0x4000)       # below normal
    if torch.cuda.is_available():
        free, total = torch.cuda.mem_get_info()
        if free < gigabytes * 1e9 + 1e9:
            raise SystemExit(f'only {free / 1e9:.1f} GB of GPU memory is free and this needs {gigabytes + 1}: close something, or try later')
        torch.cuda.set_per_process_memory_fraction(gigabytes * 1e9 / total)


def hear(model, waves, seconds=40):
    """waves: for each sound, its pieces. -> one vector a sound, the mean of its pieces, length 1. Similar lengths go together, at most
    `seconds` of sound in a batch with the padding; a batch that does not fit in the GPU memory allowed is halved."""
    import numpy as np
    import torch
    jobs = sorted(((i, p) for i, pieces in enumerate(waves) for p in pieces), key=lambda j: len(j[1]))
    batches, total = [], None
    while jobs:
        n = 1
        while n < min(len(jobs), 64) and (n + 1) * len(jobs[n][1]) <= seconds * model.rate:
            n += 1
        batches.append(jobs[:n])
        jobs = jobs[n:]
    while batches:
        batch = batches.pop()
        try:
            vectors = model.audio([p for _, p in batch])
        except torch.OutOfMemoryError:
            if len(batch) == 1:
                raise
            batches += [batch[:len(batch) // 2], batch[len(batch) // 2:]]
            vectors = None
        if vectors is None:                                    # outside the except: the error holds on to the memory
            torch.cuda.empty_cache()
            continue
        if total is None:
            total = np.zeros((len(waves), vectors.shape[1]), np.float32)
        np.add.at(total, [i for i, _ in batch], vectors)
    return total / np.maximum(np.linalg.norm(total, axis=1, keepdims=True), 1e-12)


class Clap2:
    repo, revision = 'laion/clap2-large-audioxl-s1B', '38a427312cb449e7e07ded2f79c3ccbec3d5c727'
    name = f'clap2-large@{revision[:8]}'
    rate = 32000

    def __init__(self, device, text_only=False):
        import json
        from pathlib import Path

        import open_clip
        import torch
        folder = Path(_file(self.repo, self.revision, 'open_clip_config.json')).parent
        _file(self.repo, self.revision, 'open_clip_model.safetensors')
        self.device = device
        self.model, preprocess = open_clip.create_model_from_pretrained(f'local-dir:{folder}', device=device)
        self.tokenizer = open_clip.get_tokenizer(f'local-dir:{folder}')
        self.preprocess = preprocess()
        self.model.eval()
        assert json.loads((folder / 'open_clip_config.json').read_text())['model_cfg']['audio_cfg']['sample_rate'] == self.rate
        self.torch = torch

    def audio(self, waves):
        """waves: mono float32 arrays at `rate` -> array (n, dim), length 1."""
        torch = self.torch
        items = [self.preprocess((torch.from_numpy(w)[None], self.rate)) for w in waves]
        batch = {k: torch.nn.utils.rnn.pad_sequence([x[k] for x in items], batch_first=True).to(self.device) for k in items[0]}
        with torch.inference_mode(), torch.autocast(self.device, torch.bfloat16, enabled=self.device == 'cuda'):
            return self.model.encode_audio(batch, normalize=True).float().cpu().numpy()

    def text(self, texts):
        with self.torch.inference_mode():
            return self.model.encode_text(self.tokenizer(texts).to(self.device), normalize=True).float().cpu().numpy()


class PeAv:
    repo, revision = 'facebook/pe-av-large', '0d24878d4107d64bef49e53602fc34ce6f94f6d8'
    name = f'pe-av-large@{revision[:8]}'
    rate = 48000

    def __init__(self, device, text_only=False):
        import torch
        import transformers
        from transformers import AutoTokenizer, PeAudioFeatureExtractor, PeAudioModel
        self.device, self.torch = device, torch
        transformers.logging.set_verbosity_error()             # the video half of the weights is not used, and it says so
        transformers.utils.logging.disable_progress_bar()
        self.model, self.loaded = PeAudioModel.from_pretrained(
            self.repo, revision=self.revision, local_files_only=True, use_safetensors=True, trust_remote_code=False, output_loading_info=True)
        self.model.eval()
        self.model.audio_encoder.to(device)                  # the text half stays on the CPU: a query is short, GPU memory is not ours
        self.model.audio_head.to(device)
        self.tokenizer = AutoTokenizer.from_pretrained(self.repo, revision=self.revision, local_files_only=True, trust_remote_code=False)
        self.extract = PeAudioFeatureExtractor.from_pretrained(self.repo, revision=self.revision, local_files_only=True)

    def forget_words(self):
        """Gives back the memory of the text half."""
        import gc
        self.model.text_model = self.model.text_audio_head = None
        gc.collect()

    def _unit(self, x):
        return self.torch.nn.functional.normalize(x.float(), dim=-1).cpu().numpy()

    def audio(self, waves):
        torch = self.torch
        x = self.extract(list(waves), sampling_rate=self.rate, return_tensors='pt', padding=True).to(self.device)
        with torch.inference_mode(), torch.autocast(self.device, torch.bfloat16, enabled=self.device == 'cuda'):
            return self._unit(self.model.get_audio_embeds(x['input_values'], x.get('padding_mask')))

    def text(self, texts):
        torch = self.torch
        x = self.tokenizer(texts, return_tensors='pt', padding=True, truncation=True, max_length=512)
        with torch.inference_mode():
            # get_text_audio_embeds forgets to ask for the hidden states (transformers 5.27.1); this is what forward() does.
            states = self.model.text_model(**x, output_hidden_states=True).hidden_states[-1]
            return self._unit(self.model.text_audio_head(states[:, 0]))


class PeAvWords:
    """The text half of PE-AV alone, on the CPU: a few seconds to load instead of the whole model. The same vectors as PeAv.text."""
    name = PeAv.name

    def __init__(self):
        import torch
        from safetensors import safe_open
        import transformers
        from transformers import AutoTokenizer, PeAudioConfig, PeAudioModel
        self.torch = torch
        transformers.logging.set_verbosity_error()
        config_ = PeAudioConfig.from_pretrained(PeAv.repo, revision=PeAv.revision, local_files_only=True)
        with torch.device('meta'):
            whole = PeAudioModel(config_)
        whole.text_model.rotary_emb = type(whole.text_model.rotary_emb)(config_.text_config)      # computed, not in the file
        self.parts = torch.nn.ModuleDict({'text_model': whole.text_model, 'text_audio_head': whole.text_audio_head})
        wanted = {}
        with safe_open(_file(PeAv.repo, PeAv.revision, 'model.safetensors'), 'pt') as f:
            for key in f.keys():
                short = key.removeprefix('audio_model.')
                if short.startswith(('text_model.', 'text_audio_head.')):
                    wanted[short] = f.get_tensor(key)
        self.parts.load_state_dict(wanted, strict=True, assign=True)
        self.parts.eval()
        self.tokenizer = AutoTokenizer.from_pretrained(PeAv.repo, revision=PeAv.revision, local_files_only=True, trust_remote_code=False)

    def text(self, texts):
        torch = self.torch
        x = self.tokenizer(texts, return_tensors='pt', padding=True, truncation=True, max_length=512)
        with torch.inference_mode():
            states = self.parts['text_model'](**x, output_hidden_states=True).hidden_states[-1]
            return torch.nn.functional.normalize(self.parts['text_audio_head'](states[:, 0]).float(), dim=-1).numpy()
