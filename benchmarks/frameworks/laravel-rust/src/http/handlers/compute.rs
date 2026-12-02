use sha2::{Digest, Sha256};

const BATCHES: usize = 16;

/// The algorithm of shared/ts/compute.ts and Compute.cs: 16 batches of n/16 records from a xorshift32 generator, each sorted by
/// (value, id), grouped into 64 buckets and hashed with SHA-256; the checksum is the SHA-256 of the 16 batch digests.
pub async fn checksum(n: usize, parallel: bool) -> String {
    let m = n / BATCHES;
    let mut digests = Vec::with_capacity(BATCHES);
    if parallel {
        let tasks: Vec<_> = (0..BATCHES).map(|b| tokio::task::spawn_blocking(move || batch(b, m))).collect();
        for task in tasks {
            digests.push(task.await.expect("compute batch panicked"));
        }
    } else {
        digests = tokio::task::spawn_blocking(move || (0..BATCHES).map(|b| batch(b, m)).collect()).await.expect("compute panicked");
    }
    hex(&Sha256::digest(digests.concat()))
}

fn batch(b: usize, m: usize) -> String {
    let mut s = (b as u32 + 1).wrapping_mul(2654435761);
    let mut next = move || {
        s ^= s << 13;
        s ^= s >> 17;
        s ^= s << 5;
        s
    };

    let mut records: Vec<(u32, usize, usize)> = (0..m)
        .map(|i| {
            let value = next() % 1_000_000;
            (value, b * m + i, (next() % 64) as usize)
        })
        .collect();
    records.sort_unstable_by_key(|&(value, id, _)| (value, id));

    let mut counts = [0u64; 64];
    let mut sums = [0u64; 64];
    let mut text = String::with_capacity(m * 7 + 64 * 10);
    for (index, &(value, id, group)) in records.iter().enumerate() {
        counts[group] += 1;
        sums[group] += u64::from(value);
        if index > 0 {
            text.push(',');
        }
        text.push_str(&id.to_string());
    }
    text.push('|');
    for group in 0..64 {
        if group > 0 {
            text.push(';');
        }
        text.push_str(&format!("{group}:{}:{}", counts[group], sums[group]));
    }
    hex(&Sha256::digest(text.as_bytes()))
}

fn hex(bytes: &[u8]) -> String {
    bytes.iter().map(|byte| format!("{byte:02x}")).collect()
}
