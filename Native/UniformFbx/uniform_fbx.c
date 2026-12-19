#include "ufbx/ufbx.h"
#include <stdlib.h>
#include <string.h>
#include <stdio.h>
#include <stdint.h>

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
__declspec(dllexport) int uniform_fbx_read(const void *data,size_t size,void **out,size_t *out_size,char *error,size_t error_size) {
    *out=NULL;*out_size=0;
    ufbx_load_opts opts={0};opts.target_axes=ufbx_axes_left_handed_y_up;opts.target_unit_meters=1.0;
    opts.generate_missing_normals=true;opts.ignore_animation=true;opts.node_depth_limit=256;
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
    buffer b={0};u32(&b,0x31424655);u32(&b,bones);
    for(uint32_t i=0;i<bones;i++)for(size_t j=0;j<scene->nodes.count;j++)if(ids[j]==i){str(&b,scene->nodes.data[j]->name);matrix(&b,binds[j]);break;}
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
    free(ids);free(binds);ufbx_free_scene(scene);
    if(b.failed){free(b.data);snprintf(error,error_size,"FBX exceeds import memory limit");return 0;}
    *out=b.data;*out_size=b.size;return 1;
}
