"""Optional, build-time row offsets for Marian byte matrices.

Only the self-extractor sees these offsets. No codebook is used by inference.
The signed residual of EVERY coefficient is encoded separately, including
outliers. Modular addition therefore recovers the original file byte for byte.
"""
import os
import struct

def available():
    from importlib.util import find_spec
    return find_spec("numpy") is not None

def offsets(matrix,groups):
    """Group similar rows. Integer rounding affects size only."""
    import numpy as np
    x=matrix.astype(np.float32)
    height,width=x.shape
    # Split on the dominant component first. Alternating the low-to-high
    # order of the buckets is unnecessary since labels are only local IDs.
    rows=x[::12]
    axis=np.linalg.eigh(rows.T@rows)[1][:,-1]
    if axis[np.abs(axis).argmax()]<0:axis=-axis
    order=(x@axis).argsort(kind="stable")
    idx=np.empty(height,dtype=np.uint8)
    idx[order]=(np.arange(height)*groups//height).astype(np.uint8)
    centers=np.zeros((groups,width),np.float32)
    for _ in range(16):
        packed=x[idx.argsort(kind="stable")]
        bounds=np.bincount(idx,minlength=groups).cumsum()
        start=0
        for k,end in enumerate(bounds):
            if start!=end:centers[k]=packed[start:end].mean(0)
            start=end
        squared=np.einsum("ij,ij->i",centers,centers)
        prior=idx.copy()
        for start in range(0,height,2048):
            part=x[start:start+2048]
            idx[start:start+len(part)]=(part@centers.T-.5*squared).argmax(axis=1)
        if np.array_equal(idx,prior):break
    return np.rint(centers).clip(-127,127).astype(np.int8),idx

def refine(matrix,tables):
    """Fit each row-offset table again with the other tables held fixed.

    Large coefficients should not dominate a fit aimed at compressing
    *all* symbols. Give smaller residual rows and columns more weight.
    Only the stored offsets change. The decoder still gets the exact
    residual byte for every position and uses ordinary modular addition.
    """
    import numpy as np
    h,w=matrix.shape
    block=2048
    # matrix starts as the integer residual after the first assignments.
    for _ in range(12):
        for table,ids in tables:
            values=matrix.astype(np.float32)
            row_weight=1/np.maximum(1,np.einsum("ij,ij->i",values,values)/w)
            row_weight/=row_weight.mean()
            col_weight=1/np.maximum(1,np.einsum("ij,ij->j",values,values)/h)
            del values
            matrix+=table[ids]
            scaled=table*col_weight
            cost=.5*np.einsum("ij,ij->i",scaled,table)
            totals=np.zeros(table.shape,np.float64)
            for start in range(0,h,block):
                batch=matrix[start:start+block]
                group=ids[start:start+len(batch)]
                group[:]=(batch.astype(np.float32)@scaled.T-cost).argmax(axis=1)
                order=group.argsort(kind="stable")
                used,first=np.unique(group[order],return_index=True)
                weighted=batch[order]*row_weight[start+order,None]
                totals[used]+=np.add.reduceat(weighted,first,axis=0,dtype=np.float64)
            # Shrink poorly supported offsets towards zero. Small and zero
            # entries compress better, and empty groups have a defined value.
            support=np.bincount(ids,weights=row_weight,minlength=len(table))
            table[:]=np.rint(totals/(support[:,None]+8)).clip(-127,127).astype(np.int8)
            matrix-=table[ids]

def make(data,ranges,path,enabled):
    os.environ.setdefault("OPENBLAS_NUM_THREADS","1")
    os.environ.setdefault("MKL_NUM_THREADS","1")
    if enabled:import numpy as np
    with path.open("wb") as f:
        for start,height,width in ranges:
            # A row index costs one byte at either cardinality. For the
            # larger matrix, two wide tables save the third index vector.
            groups=()
            if enabled and 16000<=height<=100000 and 128<=width<=1024:
                groups=(128,128,128) if height<48000 else (256,256)
            f.write(bytes([len(groups)]))
            if not groups:continue
            x=np.frombuffer(data,dtype=np.int8,offset=start,count=height*width).reshape(height,width)
            x=x-np.rint(x.mean(0)).astype(np.int8)
            tables=[]
            for n in groups:
                table,ids=offsets(x,n)
                tables.append((table,ids))
                x-=table[ids]
            refine(x,tables)
            for table,ids in tables:
                f.write(struct.pack("<H",len(table)))
                f.write(table.tobytes())
                f.write(ids.tobytes())
