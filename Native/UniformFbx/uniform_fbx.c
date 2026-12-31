#include "ufbx/ufbx.h"
#include <stdlib.h>
#include <string.h>
#include <stdio.h>
#include <stdint.h>
#include <math.h>

typedef struct { unsigned char *data; size_t size, capacity; int failed; } buffer;
static void put(buffer *b,const void *p,size_t n) {
    if (b->failed || n > 256*1024*1024 || b->size+n > 256*1024*1024) { b->failed=1; return; }
    if (b->size+n>b->capacity) { size_t cap=(b->size+n)*2+4096; void *p2=realloc(b->data,cap); if(!p2){b->failed=1;return;} b->data=p2;b->capacity=cap; }
    memcpy(b->data+b->size,p,n);b->size+=n;
}
static void u32(buffer *b,uint32_t v){put(b,&v,4);}
static void f32(buffer *b,double v){float f=(float)v;put(b,&f,4);}
static void str(buffer *b,ufbx_string s){u32(b,(uint32_t)s.length);put(b,s.data,s.length);}
static void vec3(buffer *b,ufbx_vec3 v){f32(b,v.x);f32(b,v.y);f32(b,v.z);}
static void matrix(buffer *b,ufbx_matrix m){for(int r=0;r<4;r++)for(int c=0;c<4;c++)f32(b,r==3?(c==3?1:0):(&m.cols[c].x)[r]);}

__declspec(dllexport) void uniform_fbx_free(void *data){free(data);}

// Pass -1 for the hierarchy and take list. Only evaluate the selected stack.
// World poses retain rotations contributed by non-skin pivots and pre-rotations.
static void world_pose(buffer *b, ufbx_node *node) {
    ufbx_transform t=ufbx_matrix_to_transform(&node->node_to_world);
    vec3(b,t.translation);
    f32(b,t.rotation.x);f32(b,t.rotation.y);f32(b,t.rotation.z);f32(b,t.rotation.w);
}
__declspec(dllexport) int character_fbx_motion(const void *data,size_t size,void **out,size_t *out_size,char *error,size_t error_size,int take) {
    *out=NULL;*out_size=0;
    ufbx_load_opts opts={0};
    opts.ignore_geometry=true;opts.ignore_embedded=true;opts.node_depth_limit=256;
    opts.target_axes=ufbx_axes_left_handed_y_up;opts.target_unit_meters=1.0;
    opts.space_conversion=UFBX_SPACE_CONVERSION_ADJUST_TRANSFORMS;
    opts.handedness_conversion_axis=UFBX_MIRROR_AXIS_Z;
    ufbx_error err;ufbx_scene *scene=ufbx_load_memory(data,size,&opts,&err);
    if(!scene){ufbx_format_error(error,error_size,&err);return 0;}
    buffer b={0};
    size_t count=scene->nodes.count;
    if(count>8192||scene->anim_stacks.count>1024){snprintf(error,error_size,"FBX hierarchy too large");goto fail;}
    u32(&b,count);
    for(size_t i=0;i<count;i++){
        ufbx_node *n=scene->nodes.data[i];
        str(&b,n->name);u32(&b,n->parent?n->parent->typed_id:UINT32_MAX);
        u32(&b,n->mesh||n->camera||n->light||n->is_root?0:n->bone?2:1);
        world_pose(&b,n);
    }
    u32(&b,scene->anim_stacks.count);
    for(size_t s=0;s<scene->anim_stacks.count;s++)str(&b,scene->anim_stacks.data[s]->name);
    if(take>=0){
        if((size_t)take>=scene->anim_stacks.count){snprintf(error,error_size,"Invalid take");goto fail;}
        ufbx_anim_stack *stack=scene->anim_stacks.data[take];
        unsigned char channels[8192]={0};
        double start=stack->time_begin,end=stack->time_end,first=INFINITY,last=-INFINITY;
        for(size_t l=0;l<stack->layers.count;l++){
            ufbx_anim_prop_list props=stack->layers.data[l]->anim_props;
            for(size_t p=0;p<props.count;p++){
                ufbx_anim_prop prop=props.data[p];
                if(!ufbx_as_node(prop.element)||!prop.anim_value)continue;
                if(strcmp(prop.prop_name.data,"Lcl Rotation")&&strcmp(prop.prop_name.data,"Lcl Translation"))continue;
                for(int k=0;k<3;k++){
                    ufbx_anim_curve *curve=prop.anim_value->curves[k];
                    if(!curve||!curve->keyframes.count)continue;
                    channels[ufbx_as_node(prop.element)->typed_id]|=strcmp(prop.prop_name.data,"Lcl Rotation")==0?1:2;
                    first=fmin(first,curve->keyframes.data[0].time);
                    last=fmax(last,curve->keyframes.data[curve->keyframes.count-1].time);
                }
            }
        }
        put(&b,channels,count);
        if(!(end>start)){start=first;end=last;}
        double frames=ceil((end-start)*60.0-1e-6);
        if(first>last||!(frames>=1))frames=-1;
        if(frames>36000||(frames+1)*count>1000000){snprintf(error,error_size,"FBX animation exceeds sample limit");goto fail;}
        u32(&b,(uint32_t)(frames+1));
        for(int f=0;f<=frames&&!b.failed;f++){
            ufbx_scene *pose=ufbx_evaluate_scene(scene,stack->anim,fmin(end,start+f/60.0),NULL,&err);
            if(!pose){ufbx_format_error(error,error_size,&err);goto fail;}
            for(size_t i=0;i<count;i++)world_pose(&b,pose->nodes.data[i]);
            ufbx_free_scene(pose);
        }
    }
    if(b.failed){snprintf(error,error_size,"FBX packet exceeds memory limit");goto fail;}
    *out=b.data;*out_size=b.size;ufbx_free_scene(scene);return 1;
fail:
    free(b.data);ufbx_free_scene(scene);return 0;
}
// Take the first stack that actually targets a retained transform. Some
// exporters write a zero-length take even though its curves span many frames.
static ufbx_anim *find_take(ufbx_scene *scene,uint32_t *ids,double *start,double *end){
    for(size_t s=0;s<scene->anim_stacks.count;s++){
        ufbx_anim_stack *stack=scene->anim_stacks.data[s];
        double first=INFINITY,last=-INFINITY;
        for(size_t l=0;l<stack->layers.count;l++){
            ufbx_anim_prop_list props=stack->layers.data[l]->anim_props;
            for(size_t p=0;p<props.count;p++){
                ufbx_anim_prop prop=props.data[p];
                ufbx_node *node=ufbx_as_node(prop.element);
                if(!node||ids[node->typed_id]==UINT32_MAX||!prop.anim_value)continue;
                if(strcmp(prop.prop_name.data,"Lcl Translation")&&strcmp(prop.prop_name.data,"Lcl Rotation")&&strcmp(prop.prop_name.data,"Lcl Scaling"))continue;
                for(int k=0;k<3;k++){
                    ufbx_anim_curve *curve=prop.anim_value->curves[k];
                    if(!curve||!curve->keyframes.count)continue;
                    first=fmin(first,curve->keyframes.data[0].time);
                    last=fmax(last,curve->keyframes.data[curve->keyframes.count-1].time);
                }
            }
        }
        if(first>last)continue;
        *start=stack->time_begin;*end=stack->time_end;
        if(!(*end>*start)){*start=first;*end=last;}
        return stack->anim;
    }
    return NULL;
}
static int read_scene(const void *data,size_t size,void **out,size_t *out_size,char *error,size_t error_size,int mode,int limit) {
    *out=NULL;*out_size=0;
    ufbx_load_opts opts={0};opts.target_axes=ufbx_axes_left_handed_y_up;opts.target_unit_meters=1.0;
    opts.generate_missing_normals=true;opts.ignore_animation=mode!=2;opts.node_depth_limit=256;
    ufbx_error err;ufbx_scene *scene=ufbx_load_memory(data,size,&opts,&err);
    if(!scene){ufbx_format_error(error,error_size,&err);return 0;}
    uint32_t *ids=malloc(scene->nodes.count*sizeof(uint32_t));ufbx_matrix *binds=malloc(scene->nodes.count*sizeof(ufbx_matrix));
    if(!ids||!binds){free(ids);free(binds);ufbx_free_scene(scene);snprintf(error,error_size,"Out of memory");return 0;}
    for(size_t i=0;i<scene->nodes.count;i++){ids[i]=UINT32_MAX;binds[i]=scene->nodes.data[i]->node_to_world;}
    uint32_t bones=0,meshes=0;
    for(size_t i=0;i<scene->nodes.count;i++){
        ufbx_node *node=scene->nodes.data[i];ufbx_mesh *mesh=node->mesh;if(!mesh)continue;
        meshes++;
        if(mesh->skin_deformers.count){ufbx_skin_deformer *skin=mesh->skin_deformers.data[0];
            for(size_t c=0;c<skin->clusters.count;c++){ufbx_skin_cluster *cl=skin->clusters.data[c];if(!cl->num_weights)continue;
                uint32_t ix=cl->bone_node->typed_id;if(ids[ix]==UINT32_MAX)ids[ix]=bones++;binds[ix]=cl->bind_to_world;
            }
        }else if(ids[node->typed_id]==UINT32_MAX)ids[node->typed_id]=bones++;
    }
    // Effect rigs retain unweighted pivots. Keep the original packet and
    // weighted-only bone indices for uniform and character imports.
    int rig=mode && (scene->skin_deformers.count>0||mode==3);
    double start=0,end=0;
    ufbx_anim *take=NULL;
    uint32_t weighted=bones;
    if(rig||mode==2){
        for(size_t j=0;j<scene->nodes.count;j++)if(ids[j]!=UINT32_MAX){
            for(ufbx_node *p=scene->nodes.data[j]->parent;p&&!p->is_root;p=p->parent)
                if(ids[p->typed_id]==UINT32_MAX)ids[p->typed_id]=bones++;
        }
        if(mode==2)take=find_take(scene,ids,&start,&end);
        if(take)rig=1;
        if(rig){
            bones=0;
            for(size_t j=0;j<scene->nodes.count;j++)if(ids[j]!=UINT32_MAX)ids[j]=bones++;
        }else bones=weighted;
    }
    buffer b={0};u32(&b,rig?0x32424655:0x31424655);u32(&b,bones);
    for(uint32_t i=0;i<bones;i++)for(size_t j=0;j<scene->nodes.count;j++)if(ids[j]==i){
        ufbx_node *node=scene->nodes.data[j];str(&b,node->name);matrix(&b,binds[j]);
        if(rig)u32(&b,node->parent?ids[node->parent->typed_id]:UINT32_MAX);
        break;
    }
    u32(&b,meshes);
    for(size_t i=0;i<scene->nodes.count;i++){
        ufbx_node *node=scene->nodes.data[i];ufbx_mesh *mesh=node->mesh;if(!mesh)continue;
        str(&b,node->name);u32(&b,(uint32_t)mesh->num_triangles*3);
        ufbx_skin_deformer *skin=mesh->skin_deformers.count?mesh->skin_deformers.data[0]:NULL;
        ufbx_matrix normals=ufbx_matrix_for_normals(&node->geometry_to_world);
        uint32_t *tri=malloc((mesh->max_face_triangles*3+3)*sizeof(uint32_t));if(!tri){b.failed=1;break;}
        for(size_t f=0;f<mesh->faces.count;f++){
            uint32_t count=ufbx_triangulate_face(tri,mesh->max_face_triangles*3+3,mesh,mesh->faces.data[f]);
            for(uint32_t t=0;t<count*3;t++){
                uint32_t ix=tri[t],v=mesh->vertex_indices.data[ix];
                vec3(&b,ufbx_transform_position(&node->geometry_to_world,ufbx_get_vertex_vec3(&mesh->vertex_position,ix)));
                vec3(&b,ufbx_transform_direction(&normals,ufbx_get_vertex_vec3(&mesh->vertex_normal,ix)));
                ufbx_vec2 uv={0};if(mesh->vertex_uv.exists)uv=ufbx_get_vertex_vec2(&mesh->vertex_uv,ix);f32(&b,uv.x);f32(&b,uv.y);
                uint32_t joint[8]={0};double weight[8]={0};
                if(skin&&v<skin->vertices.count){ufbx_skin_vertex sv=skin->vertices.data[v];
                    for(uint32_t w=0;w<sv.num_weights&&w<8;w++){ufbx_skin_weight sw=skin->weights.data[sv.weight_begin+w];ufbx_skin_cluster *cl=skin->clusters.data[sw.cluster_index];joint[w]=ids[cl->bone_node->typed_id];weight[w]=sw.weight;}
                }else {joint[0]=ids[node->typed_id];weight[0]=1;}
                for(int w=0;w<8;w++)u32(&b,joint[w]);for(int w=0;w<8;w++)f32(&b,weight[w]);
            }
        }
        free(tri);
    }
    if(take&&!b.failed){
        double duration=end-start;
        if(!isfinite(duration)||duration<0||limit<0||!bones){snprintf(error,error_size,"Invalid FBX animation range");goto fail;}
        double frames=ceil(duration*60.0-1e-6);
        uint32_t samples=1+(uint32_t)fmin(frames,limit);
        if(samples>36001||samples>1000000/bones){snprintf(error,error_size,"FBX animation exceeds sample limit");goto fail;}
        u32(&b,samples);
        for(uint32_t f=0;f<samples&&!b.failed;f++){
            ufbx_scene *pose=ufbx_evaluate_scene(scene,take,fmin(end,start+f/60.0),NULL,&err);
            if(!pose){ufbx_format_error(error,error_size,&err);goto fail;}
            for(size_t j=0;j<scene->nodes.count;j++)if(ids[j]!=UINT32_MAX){
                ufbx_node *node=pose->nodes.data[j];
                const ufbx_matrix *m=node->parent&&!node->parent->is_root?&node->node_to_parent:&node->node_to_world;
                ufbx_transform t=ufbx_matrix_to_transform(m);
                vec3(&b,t.translation);vec3(&b,t.scale);
                f32(&b,t.rotation.x);f32(&b,t.rotation.y);f32(&b,t.rotation.z);f32(&b,t.rotation.w);
            }
            ufbx_free_scene(pose);
        }
    }
    free(ids);free(binds);ufbx_free_scene(scene);
    if(b.failed){free(b.data);snprintf(error,error_size,"FBX exceeds import memory limit");return 0;}
    *out=b.data;*out_size=b.size;return 1;
fail:
    free(b.data);free(ids);free(binds);ufbx_free_scene(scene);return 0;
}
__declspec(dllexport) int uniform_fbx_read(const void *data,size_t size,void **out,size_t *out_size,char *error,size_t error_size) {
    return read_scene(data,size,out,out_size,error,error_size,0,0);
}
__declspec(dllexport) int effect_fbx_read(const void *data,size_t size,void **out,size_t *out_size,char *error,size_t error_size) {
    return read_scene(data,size,out,out_size,error,error_size,1,0);
}
// A negative limit restores an already baked rig without resampling its take.
__declspec(dllexport) int effect_fbx_motion(const void *data,size_t size,void **out,size_t *out_size,char *error,size_t error_size,int limit) {
    return read_scene(data,size,out,out_size,error,error_size,limit<0?3:2,limit);
}
