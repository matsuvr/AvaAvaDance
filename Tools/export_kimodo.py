"""Export the pinned Kimodo denoiser and SOMA30 feature decoder for Windows."""

import argparse
import hashlib
import json
from pathlib import Path

import torch
import torch.nn.functional as F
from kimodo.model.loading import instantiate_from_dict
from omegaconf import OmegaConf


REVISION = "032d1ee4725587b04615d765243a9ce40ad17915"
WEIGHTS = "47069e4044f8c6ef48d5f68d992e23557bbd955fd9f21af5eb641f64d05de743"
PROJECTION = "9fc4edb9cbb6f9fd8ba91e9e79f131cf1d3483d74a5925a8dfbdab96c6fc07a0"


class ProjectedText(torch.nn.Module):
    def __init__(self, linear, begin):
        super().__init__()
        self.register_buffer("bias", linear.bias.detach())
        self.begin = begin

    def forward(self, text):
        return text[..., self.begin:self.begin + 1024] + self.bias


class Denoiser(torch.nn.Module):
    def __init__(self, model):
        super().__init__()
        self.denoiser = model.denoiser
        self.rep = model.motion_rep

    def forward(self, motion, condition, timestep):
        valid = torch.ones_like(motion[..., 0], dtype=torch.bool)
        has_text = (condition != 0).any(dim=-1)
        heading = torch.zeros_like(timestep, dtype=motion.dtype)
        clean = self.denoiser(2.0, motion, valid, condition, has_text, timestep, heading, cfg_type="regular")
        raw = self.rep.unnormalize(clean)
        features = self.rep.slice_dict
        pose = torch.cat([raw[..., features[name]] for name in ("root_pos", "global_rot_data", "foot_contacts")], -1)
        return clean, pose, self.rep.skeleton.neutral_joints.float()


class ExportAttention(torch.nn.MultiheadAttention):
    """Keep source and target axes dynamic in the ONNX attention reshapes."""

    def forward(self, query, key, value, key_padding_mask=None, need_weights=False, attn_mask=None,
                average_attn_weights=True, is_causal=False):
        batch, frames, _ = query.shape
        qkv = F.linear(query, self.in_proj_weight, self.in_proj_bias)
        qkv = qkv.reshape(batch, frames, 3, self.num_heads, self.head_dim).permute(2, 0, 3, 1, 4)
        q, k, v = qkv.unbind(0)
        scores = (q * self.head_dim ** -0.5) @ k.transpose(-2, -1)
        if key_padding_mask is not None:
            scores = scores + key_padding_mask[:, None, None, :]
        attended = (scores.softmax(dim=-1) @ v).transpose(1, 2).reshape(batch, frames, self.embed_dim)
        return self.out_proj(attended), None


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("checkpoint", type=Path, help="Hugging Face snapshot for " + REVISION)
    parser.add_argument("output", type=Path, help="Destination kimodo-denoiser.onnx")
    args = parser.parse_args()
    checkpoint = args.checkpoint.absolute()
    with (checkpoint / "model.safetensors").open("rb") as weights:
        if hashlib.file_digest(weights, "sha256").hexdigest() != WEIGHTS:
            raise ValueError("Expected Kimodo checkpoint revision " + REVISION)
    config = OmegaConf.merge(OmegaConf.load(checkpoint / "config.yaml"),
                             {"checkpoint_dir": str(checkpoint)})
    model_config = OmegaConf.to_container(config, resolve=True)
    del model_config["checkpoint_dir"]
    model = instantiate_from_dict(model_config, overrides={"device": "cpu", "text_encoder": None}).eval()
    stages = model.denoiser.model
    root, body = stages.root_model.embed_text, stages.body_model.embed_text
    digest = hashlib.sha256(b"ardy-text-projections-f32-v1\0")
    for name, param in (("root_weight", root.weight), ("body_weight", body.weight),
                        ("root_bias", root.bias), ("body_bias", body.bias)):
        array = param.detach().float().cpu().numpy().astype("<f4", copy=False)
        digest.update(name.encode("ascii") + b"\0")
        digest.update(json.dumps(list(array.shape), separators=(",", ":")).encode("ascii") + b"\0")
        digest.update(array.tobytes())
    if digest.hexdigest() != PROJECTION:
        raise ValueError("Kimodo's text projections do not match the v4 condition head")
    if model.motion_rep.motion_rep_dim != 366:
        raise ValueError("Expected the SOMA30 Ardy motion representation")
    stages.root_model.embed_text = ProjectedText(root, 0)
    stages.body_model.embed_text = ProjectedText(body, 1024)
    torch.backends.mha.set_fastpath_enabled(False)
    for stage in (stages.root_model, stages.body_model):
        for layer in stage.seqTransEncoder.layers:
            original = layer.self_attn
            replacement = ExportAttention(original.embed_dim, original.num_heads, batch_first=True)
            replacement.load_state_dict(original.state_dict())
            layer.self_attn = replacement

    denoiser = Denoiser(model).eval()
    torch.set_num_threads(4)
    example = (torch.zeros(1, 60, 366), torch.ones(1, 1, 2048), torch.tensor([999]))
    args.output.parent.mkdir(parents=True, exist_ok=True)
    with torch.no_grad():
        torch.onnx.export(denoiser, example, args.output, dynamo=False, opset_version=20,
                          input_names=["motion", "condition", "timestep"],
                          output_names=["clean", "pose", "reference"],
                          dynamic_axes={"motion": {1: "frames"}, "clean": {1: "frames"}, "pose": {1: "frames"}})


if __name__ == "__main__":
    main()
